using System.Diagnostics;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class RagOrchestrator(IRagRetriever retriever, IRagContextBuilder contextBuilder,
    IRagPromptBuilder promptBuilder, IChatService chat, IOptions<RagOptions> options,
    ITokenEstimator tokens) : IRagOrchestrator
{
    public async Task<RagResponse> AskAsync(RagRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        using var activity = AiTelemetry.ActivitySource.StartActivity("rag.ask");
        var started = Stopwatch.GetTimestamp();
        var status = "success";
        activity?.SetTag("rag.reranking.enabled", request.EnableReranking);
        try
        {
            var settings = options.Value;
            if (string.IsNullOrWhiteSpace(request.Question))
                throw new RagValidationException("Question is required.");
            if (request.Question.Length > settings.MaxQuestionLength)
                throw new RagValidationException($"Question cannot exceed {settings.MaxQuestionLength} characters.");
            if (request.TopK < 1 || request.TopK > settings.MaxTopK)
                throw new RagValidationException($"TopK must be between 1 and {settings.MaxTopK}.");
            MetadataJson.ValidateFilters(request.Filters);

            var evidence = await retriever.RetrieveAsync(new RagRetrievalRequest(
                request.Question, request.TopK, request.Filters, request.EnableReranking), cancellationToken);
            activity?.SetTag("rag.evidence.retrieved", evidence.Count);
            cancellationToken.ThrowIfCancellationRequested();
            var context = contextBuilder.Build(evidence);
            activity?.SetTag("rag.evidence.included", context.Evidence.Count);
            activity?.SetTag("rag.context.tokens", context.TokenCount);
            if (!context.HasEvidence)
            {
                activity?.SetTag("rag.has_evidence", false);
                activity?.SetStatus(ActivityStatusCode.Ok);
                return new RagResponse("I do not have enough information in the provided documents to answer this question.");
            }

            var prompt = await promptBuilder.BuildAsync(request, context, cancellationToken);
            var inputTokens = tokens.Estimate(prompt.Template.SystemPrompt) + tokens.Estimate(prompt.Template.UserPrompt);
            if ((long)inputTokens + settings.MaxOutputTokens > settings.ModelContextWindowTokens)
                throw new InvalidOperationException("The RAG prompt exceeds the configured model context window.");

            string answer;
            using (var generation = AiTelemetry.ActivitySource.StartActivity("rag.generate"))
            {
                try
                {
                    answer = await chat.GenerateRagAnswerAsync(prompt.Template.SystemPrompt, prompt.Template.UserPrompt,
                        settings.MaxOutputTokens, settings.Temperature, cancellationToken);
                    generation?.SetStatus(ActivityStatusCode.Ok);
                }
                catch (Exception exception)
                {
                    generation?.SetTag("error.type", exception.GetType().Name);
                    generation?.SetStatus(ActivityStatusCode.Error);
                    throw;
                }
            }
            activity?.SetTag("rag.has_evidence", true);
            activity?.SetStatus(ActivityStatusCode.Ok);
            return new RagResponse(answer)
            {
                Sources = request.IncludeSources ? context.Evidence.Select(item => new RagSource(
                    item.DocumentId, item.ChunkId, item.Title, item.Metadata)).ToArray() : []
            };
        }
        catch (Exception exception)
        {
            status = exception is OperationCanceledException && cancellationToken.IsCancellationRequested ? "cancelled" : "error";
            activity?.SetTag("error.type", exception.GetType().Name);
            if (status == "error") activity?.SetStatus(ActivityStatusCode.Error);
            throw;
        }
        finally
        {
            activity?.SetTag("rag.status", status);
            var tags = new TagList { { "operation_type", "rag" }, { "operation_name", "ask" }, { "status", status } };
            AiTelemetry.Operations.Add(1, tags);
            AiTelemetry.OperationDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, tags);
        }
    }
}
