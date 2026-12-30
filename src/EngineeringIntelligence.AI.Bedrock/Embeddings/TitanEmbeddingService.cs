using System.Diagnostics;
using System.Text.Json;
using Amazon.BedrockRuntime;
using Amazon.BedrockRuntime.Model;
using Amazon.Runtime;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.AI.Bedrock;

public sealed class TitanEmbeddingService(
    IAmazonBedrockRuntime bedrockRuntime,
    IOptions<BedrockOptions> options,
    [FromKeyedServices(ServiceRegistration.EmbeddingPipelineKey)] AiResiliencePipeline pipeline,
    AiConcurrencyLimiter concurrency,
    AiOperationObserver observer,
    ILogger<TitanEmbeddingService> logger) : IEmbeddingService
{
    private const double NormalizationTolerance = 0.001;
    private readonly BedrockOptions _options = options.Value;

    public Task<EmbeddingResult> EmbedAsync(string text, CancellationToken cancellationToken = default)
        => EmbedAsync(text, new EmbeddingProfile(Guid.Empty, "configured", _options.EmbeddingModel,
            _options.EmbeddingDimensions, _options.NormalizeEmbeddings), cancellationToken);

    public async Task<EmbeddingResult> EmbedAsync(string text, EmbeddingProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.ModelId);
        if (profile.Dimensions is not (256 or 512 or 1024))
            throw new ArgumentOutOfRangeException(nameof(profile), "Titan embedding dimensions must be 256, 512 or 1024.");
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (text.Length > 50_000)
            throw new ArgumentException("Embedding input exceeds 50,000 characters.", nameof(text));

        var stopwatch = Stopwatch.StartNew();
        using var operation = observer.Begin("embedding", "generate", simulated: false);
        operation.Activity?.SetTag("gen_ai.request.model", profile.ModelId);
        operation.Activity?.SetTag("ai.embedding.dimensions", profile.Dimensions);
        AiTelemetry.RecordInvocation(profile.ModelId, streaming: false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                inputText = text,
                dimensions = profile.Dimensions,
                normalize = profile.Normalize
            });
            var result = await pipeline.ExecuteAsync(
                ct => InvokeAttemptAsync(payload, profile, ct, cancellationToken),
                cancellationToken,
                modelId: profile.ModelId,
                acquireAttemptLease: async ct => await concurrency.AcquireAsync(ct));

            stopwatch.Stop();
            operation.Activity?.SetTag("gen_ai.usage.input_tokens", result.InputTextTokenCount);
            operation.Activity?.SetTag("ai.embedding.success", true);
            operation.Activity?.SetStatus(ActivityStatusCode.Ok);
            logger.LogInformation(
                "Generated embedding using {ModelId} with {Dimensions} dimensions and {InputTokens} input tokens in {DurationMs} ms",
                profile.ModelId, result.Embedding.Length, result.InputTextTokenCount, stopwatch.ElapsedMilliseconds);
            return new EmbeddingResult(profile.ModelId, result.Embedding, result.InputTextTokenCount, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception exception)
        {
            operation.Fail(exception, cancellationToken);
            operation.Activity?.SetTag("ai.embedding.success", false);
            throw;
        }
        finally
        {
            operation.Activity?.SetTag("ai.embedding.duration_ms", stopwatch.Elapsed.TotalMilliseconds);
        }
    }

    private async Task<TitanEmbeddingResponse> InvokeAttemptAsync(byte[] payload, EmbeddingProfile profile, CancellationToken attemptToken, CancellationToken callerToken)
    {
        using var operation = observer.Begin("model", profile.ModelId, simulated: false);
        var usageRecorded = false;
        try
        {
            // A fresh stream is required for every retry; an SDK attempt consumes it.
            using var requestBody = new MemoryStream(payload, writable: false);
            var request = new InvokeModelRequest
            {
                ModelId = profile.ModelId,
                ContentType = "application/json",
                Accept = "application/json",
                Body = requestBody
            };
            InvokeModelResponse response;
            try { response = await bedrockRuntime.InvokeModelAsync(request, attemptToken); }
            catch (AmazonServiceException exception) { throw BedrockExceptionMapper.Map(exception); }

            using var responseBody = response.Body ?? throw new InvalidDataException("Bedrock returned an empty response body.");
            var result = await JsonSerializer.DeserializeAsync<TitanEmbeddingResponse>(responseBody, cancellationToken: attemptToken)
                ?? throw new InvalidDataException("Bedrock returned an empty response.");
            if (result.InputTextTokenCount < 0) throw new InvalidDataException("Bedrock returned an invalid input token count.");
            AiRequestUsageCapture.Current?.Record(profile.ModelId, result.InputTextTokenCount, 0, embedding: true);
            usageRecorded = true;

            // Titan has no configured price in the chat ledger. Record known tokens
            // once without inventing a cost estimate or altering Module 2 budgets.
            AiTelemetry.RecordUsage(profile.ModelId, result.InputTextTokenCount, 0, estimatedCostUsd: null, simulated: false);
            operation.Activity?.SetTag("ai.embedding.dimensions", result.Embedding?.Length ?? 0);
            ValidateVector(result.Embedding, profile);
            return result;
        }
        catch (Exception exception)
        {
            if (!usageRecorded) AiRequestUsageCapture.Current?.RecordUnknown(embedding: true);
            operation.Fail(exception, callerToken);
            if (exception is JsonException or InvalidDataException)
                throw new AiProviderException(AiProviderFailure.InvalidResponse, exception);
            throw;
        }
    }

    private static void ValidateVector(float[]? embedding, EmbeddingProfile profile)
    {
        if (embedding is not { Length: > 0 }) throw new InvalidDataException("Bedrock returned an empty embedding.");
        if (embedding.Length != profile.Dimensions)
            throw new InvalidDataException($"Expected {profile.Dimensions} dimensions but received {embedding.Length}.");

        var squaredMagnitude = 0d;
        foreach (var value in embedding)
        {
            if (!float.IsFinite(value)) throw new InvalidDataException("Embedding contains invalid numerical values.");
            squaredMagnitude += (double)value * value;
        }
        if (profile.Normalize && Math.Abs(Math.Sqrt(squaredMagnitude) - 1d) > NormalizationTolerance)
            throw new InvalidDataException("Embedding magnitude is not approximately one.");
    }
}
