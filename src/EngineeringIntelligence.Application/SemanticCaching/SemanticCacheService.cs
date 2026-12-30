using System.Diagnostics;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class SemanticCacheService(ICacheContextResolver contexts, ICacheKeyGenerator keys,
    ICacheEligibilityPolicy eligibility, IExactResponseCache exact, ISemanticCacheRepository repository,
    ISemanticMatchValidator validator, IEmbeddingService embeddings, IModelInvoker model,
    AiCostCalculator costs, CacheRequestCoordinator coordinator, CacheInfrastructureGuard guard,
    IOptions<SemanticCacheOptions> options, TimeProvider time) : ISemanticCacheService
{
    public async Task<SemanticCacheResponse> AskAsync(string question, CancellationToken token = default)
    {
        try { return await AskCoreAsync(question, token); }
        catch (OperationCanceledException)
        {
            CacheMetrics.Requests.Add(1, new KeyValuePair<string, object?>("status", "Cancelled"));
            throw;
        }
        catch (Exception)
        {
            CacheMetrics.Requests.Add(1, new KeyValuePair<string, object?>("status", "Error"));
            throw;
        }
    }
    private async Task<SemanticCacheResponse> AskCoreAsync(string question, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        if (question.Length > options.Value.MaxQuestionLength) throw new ArgumentException("Question exceeds the configured limit.");
        var total = Stopwatch.StartNew();
        using var usage = new AiRequestUsageCapture();
        var context = await contexts.ResolveAsync(token);
        var enabled = options.Value.Enabled && (options.Value.ExactCacheEnabled || options.Value.SemanticCacheEnabled)
            && context.Embedding.VersionId != Guid.Empty && eligibility.CanCacheQuestion(question, context);
        if (!enabled)
            return Finish(await GenerateAsync(question, context, null, null, 0, false, 0, token), total);

        var lookup = Stopwatch.StartNew();
        var generation = await guard.RunAsync("generation", ct => repository.GetGenerationAsync(keys.OwnerHash(context), ct), token);
        if (!generation.Success)
            return Finish(await GenerateAsync(question, context, null, null, 0, false, lookup.Elapsed.TotalMilliseconds, token), total);
        var scope = keys.Scope(context, generation.Value);
        var hit = await ExactAsync(scope, question, token);
        if (hit is not null) return Finish(Hit(hit, "ExactHit", null, 0, 0, false, lookup.Elapsed.TotalMilliseconds), total);
        var coordinated = await coordinator.RunAsync(keys.ExactKey(scope, question), async () =>
        {
            // Invalidation while waiting must fence this wave's reads and writes.
            var current = await guard.RunAsync("generation", ct => repository.GetGenerationAsync(scope.OwnerHash, ct), token);
            if (!current.Success || current.Value != scope.Generation)
                return await GenerateAsync(question, context, null, null, 0, false, lookup.Elapsed.TotalMilliseconds, token);
            var recheck = await ExactAsync(scope, question, token);
            if (recheck is not null) return Hit(recheck, "ExactHit", null, 0, 0, false, lookup.Elapsed.TotalMilliseconds);
            EmbeddingResult? vector = null;
            var embeddingCalled = false;
            if (options.Value.SemanticCacheEnabled)
            {
                embeddingCalled = true;
                // An embedding failure degrades to generation; caller cancellation always propagates.
                using var span = AiTelemetry.ActivitySource.StartActivity("cache.embedding");
                try { vector = await embeddings.EmbedAsync(question, context.Embedding, token); }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { CacheMetrics.Errors.Add(1, new KeyValuePair<string, object?>("operation", "embedding")); }
                if (vector is not null)
                {
                    var embeddingCost = costs.Calculate(vector.ModelId, vector.InputTokens, 0);
                    var candidates = await guard.RunAsync("vector.search", ct => repository.SearchAsync(scope,
                        context.Embedding, vector.Embedding, options.Value.CandidateCount, ct), token);
                    if (candidates.Success)
                        foreach (var candidate in candidates.Value!)
                        {
                            using var validation = AiTelemetry.ActivitySource.StartActivity("cache.validation");
                            CacheMetrics.Similarity.Record(candidate.Similarity);
                            if (!Valid(candidate.Answer, scope) || !validator.IsMatch(question, candidate.Answer.Question,
                                candidate.Similarity, options.Value.SimilarityThreshold))
                            {
                                CacheMetrics.Rejected.Add(1);
                                continue;
                            }
                            await PromoteAsync(scope, question, candidate.Answer, token);
                            await TouchAsync(scope, candidate.Answer.Id, token);
                            return Hit(candidate.Answer, "SemanticHit", candidate.Similarity, vector.InputTokens,
                                embeddingCost, true, lookup.Elapsed.TotalMilliseconds);
                        }
                }
            }
            return await GenerateAsync(question, context, scope, vector, vector?.InputTokens ?? 0,
                embeddingCalled, lookup.Elapsed.TotalMilliseconds, token);
        }, token);
        var result = coordinated.Response;
        if (coordinated.Shared) result = result with
        {
            CacheStatus = "Coalesced",
            BedrockGenerationCalled = false,
            EmbeddingGenerationCalled = false,
            Usage = new(0, 0, 0, 0, result.Usage.EstimatedAvoidedGenerationCost > 0
                ? result.Usage.EstimatedAvoidedGenerationCost
                : result.Usage.EstimatedInferenceCost - (result.EmbeddingGenerationCalled
                    ? costs.Calculate(context.Embedding.ModelId, result.Usage.EmbeddingInputTokens, 0) : 0))
        };
        return Finish(result, total);
    }

    private async Task<SemanticCacheResponse> GenerateAsync(string question, CacheExecutionContext context, CacheScope? scope,
        EmbeddingResult? vector, int embeddingTokens, bool embeddingCalled, double lookupMs, CancellationToken token)
    {
        using var span = AiTelemetry.ActivitySource.StartActivity("cache.generate");
        var generated = await model.InvokeAsync(ModelRequests.Text(context.ModelId, context.SystemPrompt, question,
            context.MaxTokens, context.Temperature), token);
        token.ThrowIfCancellationRequested();
        var response = string.Concat(generated.Output?.Message.Content.Select(c => c.Text) ?? []);
        if (string.IsNullOrWhiteSpace(response)) throw new InvalidOperationException("Generation returned no text.");
        var input = generated.Usage?.InputTokens ?? 0;
        var output = generated.Usage?.OutputTokens ?? 0;
        var generationCost = costs.Calculate(context.ModelId, input, output);
        var inferenceCost = generationCost + (vector is null ? 0 : costs.Calculate(vector.ModelId, embeddingTokens, 0));
        Guid? entryId = null;
        if (scope is not null && eligibility.CanCacheResponse(response, generated))
        {
            var now = time.GetUtcNow();
            var entry = new CachedAnswer(Guid.NewGuid(), scope.OwnerHash, scope.ScopeHash, scope.Generation,
                question, keys.QuestionHash(question), response, context.Embedding.VersionId.ToString(),
                vector?.Dimensions ?? 0, context.ModelId, context.PromptVersion, options.Value.CacheVersion,
                input, output, generationCost, now, now.AddMinutes(options.Value.SemanticCacheTtlMinutes));
            var saved = await guard.RunAsync("postgres.write", ct => repository.UpsertAsync(scope, entry, vector?.Embedding, ct), token);
            if (saved is { Success: true, Value: not null })
            {
                entryId = saved.Value.Id;
                await PromoteAsync(scope, question, saved.Value, token);
            }
        }
        return new(response, scope is null ? "Bypass" : "Miss", null, entryId, lookupMs, 0, true, embeddingCalled,
            new(input, output, embeddingTokens, inferenceCost, 0)
            {
                EstimatedEmbeddingCost = inferenceCost - generationCost,
                UnknownInferenceAttempts = generated.Usage is { InputTokens: >= 0, OutputTokens: >= 0 } ? 0 : 1
            });
    }

    private async Task<CachedAnswer?> ExactAsync(CacheScope scope, string question, CancellationToken token)
    {
        if (!options.Value.ExactCacheEnabled) return null;
        var result = await guard.RunAsync("redis.lookup", ct => exact.GetAsync(keys.ExactKey(scope, question), ct), token);
        if (!result.Success || result.Value is null || !Valid(result.Value, scope)) return null;
        await TouchAsync(scope, result.Value.Id, token);
        return result.Value;
    }
    private bool Valid(CachedAnswer answer, CacheScope scope) => answer.ScopeHash == scope.ScopeHash
        && answer.OwnerHash == scope.OwnerHash && answer.Generation == scope.Generation && answer.ExpiresAt > time.GetUtcNow();
    private async Task TouchAsync(CacheScope scope, Guid id, CancellationToken token) =>
        await guard.RunAsync("postgres.touch", async ct => { await repository.TouchAsync(scope, id, ct); return true; }, token);
    private async Task PromoteAsync(CacheScope scope, string question, CachedAnswer entry, CancellationToken token)
    {
        if (!options.Value.ExactCacheEnabled) return;
        var ttl = entry.ExpiresAt - time.GetUtcNow();
        ttl = TimeSpan.FromMinutes(options.Value.ExactCacheTtlMinutes) < ttl ? TimeSpan.FromMinutes(options.Value.ExactCacheTtlMinutes) : ttl;
        if (ttl <= TimeSpan.Zero) return;
        await guard.RunAsync("redis.write", async ct => { await exact.SetAsync(keys.ExactKey(scope, question), entry, ttl, ct); return true; }, token);
    }
    private static SemanticCacheResponse Hit(CachedAnswer entry, string status, double? similarity, int embeddingTokens,
        decimal cost, bool embeddingCalled, double lookupMs) => new(entry.Response, status, similarity, entry.Id,
        lookupMs, 0, false, embeddingCalled, new(0, 0, embeddingTokens, cost, entry.EstimatedGenerationCost) { EstimatedEmbeddingCost = cost });
    private SemanticCacheResponse Finish(SemanticCacheResponse response, Stopwatch total)
    {
        if (response.CacheStatus != "Coalesced" && AiRequestUsageCapture.Current is { } capture)
        {
            var observed = capture.Snapshot(costs);
            var usage = response.Usage;
            var embeddingCost = observed.EmbeddingAttempts > 0 ? observed.EmbeddingCost : usage.EstimatedEmbeddingCost;
            var generationCost = observed.GenerationAttempts > 0 ? observed.GenerationCost : usage.EstimatedInferenceCost - usage.EstimatedEmbeddingCost;
            response = response with
            {
                Usage = usage with
                {
                    GenerationInputTokens = observed.GenerationAttempts > 0 ? observed.Input : usage.GenerationInputTokens,
                    GenerationOutputTokens = observed.GenerationAttempts > 0 ? observed.Output : usage.GenerationOutputTokens,
                    EmbeddingInputTokens = observed.EmbeddingAttempts > 0 ? observed.EmbeddingInput : usage.EmbeddingInputTokens,
                    EstimatedInferenceCost = generationCost + embeddingCost,
                    EstimatedEmbeddingCost = embeddingCost,
                    UnknownInferenceAttempts = Math.Max(usage.UnknownInferenceAttempts, observed.Unknown)
                }
            };
        }
        CacheMetrics.Requests.Add(1, new KeyValuePair<string, object?>("status", response.CacheStatus));
        CacheMetrics.LookupDuration.Record(response.CacheLookupDurationMs);
        CacheMetrics.AvoidedCost.Add((double)response.Usage.EstimatedAvoidedGenerationCost);
        CacheMetrics.EmbeddingCost.Add((double)response.Usage.EstimatedEmbeddingCost);
        return response with { TotalRequestDurationMs = total.Elapsed.TotalMilliseconds };
    }
}
