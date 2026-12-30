using System.Collections.Concurrent;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class SemanticCacheTests
{
    [Fact]
    public async Task CacheInfrastructureTimeout_DegradesWithoutThrowing()
    {
        var guard = new CacheInfrastructureGuard(Options.Create(new SemanticCacheOptions { InfrastructureTimeoutMilliseconds = 50 }));
        var result = await guard.RunAsync("redis.lookup", async token => { await Task.Delay(5000, token); return 1; }, default);
        Assert.False(result.Success);
    }
    [Fact]
    public async Task CacheInfrastructureCancellation_IsNeverSwallowed()
    {
        var guard = new CacheInfrastructureGuard(Options.Create(new SemanticCacheOptions()));
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => guard.RunAsync("redis.lookup",
            async token => { await Task.Delay(100, token); return 1; }, cancelled.Token));
    }
    [Fact]
    public async Task CurrentRequestUsage_IncludesObservedRetriesAndMarksUnknownAttempts()
    {
        var h = new Harness(); h.Model.ObserveRetries = true;
        var result = await h.Service.AskAsync("Explain SQL indexing?");
        Assert.Equal(11, result.Usage.GenerationInputTokens);
        Assert.Equal(22, result.Usage.GenerationOutputTokens);
        Assert.Equal(.00005506m, result.Usage.EstimatedInferenceCost);
        Assert.Equal(1, result.Usage.UnknownInferenceAttempts); Assert.False(result.Usage.IsComplete);
        Assert.Equal(.00005m, h.Repository.Answers.Values.Single().EstimatedGenerationCost);
        Assert.Null(AiRequestUsageCapture.Current);
    }
    [Fact]
    public void UsageCapture_NestsWithoutLeakingBetweenRequests()
    {
        using (var outer = new AiRequestUsageCapture())
        {
            using (var inner = new AiRequestUsageCapture()) Assert.Same(inner, AiRequestUsageCapture.Current);
            Assert.Same(outer, AiRequestUsageCapture.Current);
        }
        Assert.Null(AiRequestUsageCapture.Current);
    }
    [Fact]
    public async Task MissThenExactHit_ReportsOnlyCurrentUsage()
    {
        var h = new Harness();
        var miss = await h.Service.AskAsync("What is HTTP caching?");
        Assert.Equal("Miss", miss.CacheStatus);
        Assert.True(miss.BedrockGenerationCalled); Assert.True(miss.EmbeddingGenerationCalled);
        Assert.Equal(10, miss.Usage.GenerationInputTokens); Assert.Equal(3, miss.Usage.EmbeddingInputTokens);
        Assert.Equal(.00005006m, miss.Usage.EstimatedInferenceCost);
        var hit = await h.Service.AskAsync("What is HTTP caching?");
        Assert.Equal("ExactHit", hit.CacheStatus); Assert.False(hit.BedrockGenerationCalled);
        Assert.False(hit.EmbeddingGenerationCalled); Assert.Equal(0, hit.Usage.EstimatedInferenceCost);
        Assert.Equal(.00005m, hit.Usage.EstimatedAvoidedGenerationCost);
        Assert.Equal(1, h.Model.Calls); Assert.Equal(1, h.Embeddings.Calls);
    }
    [Fact]
    public async Task SemanticHit_PromotesIncomingExactKeyAndReusesMissEmbedding()
    {
        var h = new Harness();
        await h.Service.AskAsync("What is HTTP caching?");
        Assert.Equal(1, h.Embeddings.Calls);
        var hit = await h.Service.AskAsync("Explain HTTP caching?");
        Assert.Equal("SemanticHit", hit.CacheStatus); Assert.Equal(1, hit.SimilarityScore);
        Assert.Equal(.00000006m, hit.Usage.EstimatedInferenceCost);
        Assert.Equal("ExactHit", (await h.Service.AskAsync("Explain HTTP caching?")).CacheStatus);
        Assert.Equal(1, h.Model.Calls); Assert.Equal(2, h.Exact.Values.Count);
        Assert.Equal(2, h.Embeddings.Calls);
    }
    [Theory]
    [InlineData("What does HTTP 400 mean?", "What does HTTP 500 mean?")]
    [InlineData("How to enable HTTP caching?", "How to disable HTTP caching?")]
    [InlineData("Why use SQL transactions?", "Why not use SQL transactions?")]
    [InlineData("Explain .NET 8 dependency injection", "Explain .NET 9 dependency injection")]
    [InlineData("Explain Redis in production", "Explain Redis in staging")]
    public async Task Conflicts_AreNeverReused(string first, string next)
    {
        var h = new Harness(); await h.Service.AskAsync(first);
        Assert.Equal("Miss", (await h.Service.AskAsync(next)).CacheStatus);
        Assert.Equal(2, h.Model.Calls);
    }
    [Fact]
    public async Task BelowThreshold_Generates()
    {
        var h = new Harness(); await h.Service.AskAsync("What is SQL indexing?"); h.Repository.Similarity = .94;
        Assert.Equal("Miss", (await h.Service.AskAsync("Explain database indexes?")).CacheStatus);
    }
    [Theory]
    [InlineData("tenant")]
    [InlineData("user")]
    [InlineData("permission")]
    [InlineData("prompt")]
    [InlineData("prompt-content")]
    [InlineData("embedding")]
    [InlineData("dimensions")]
    [InlineData("model")]
    [InlineData("settings")]
    [InlineData("language")]
    [InlineData("cache-version")]
    [InlineData("threshold")]
    public async Task ContextChanges_IsolateBothLayers(string change)
    {
        var h = new Harness(); await h.Service.AskAsync("What is HTTP caching?");
        var c = h.Context.Current;
        h.Context.Current = change switch
        {
            "tenant" => c with { Identity = c.Identity with { TenantId = "tenant-b" } },
            "user" => c with { Identity = c.Identity with { UserId = "user-b" } },
            "permission" => c with { Identity = c.Identity with { PermissionVersion = "p2" } },
            "prompt" => c with { PromptVersion = "prompt-v2" },
            "prompt-content" => c with { SystemPrompt = "Changed instructions" },
            "embedding" => c with { Embedding = c.Embedding with { VersionId = Guid.NewGuid(), Version = "v2" } },
            "dimensions" => c with { Embedding = c.Embedding with { Dimensions = 512 } },
            "model" => c with { ModelId = "other" },
            "settings" => c with { Temperature = .1f },
            "language" => c with { Language = "fr" },
            _ => c
        };
        if (change == "cache-version") h.Options.CacheVersion = "v2";
        if (change == "threshold") h.Options.SimilarityThreshold = .97;
        var result = await h.Service.AskAsync("What is HTTP caching?");
        Assert.True(result.BedrockGenerationCalled); Assert.Equal(2, h.Model.Calls);
    }
    [Fact]
    public async Task Expiration_PreventsBothKindsOfHits()
    {
        var h = new Harness(); await h.Service.AskAsync("What is HTTP caching?");
        h.Time.UtcNow += TimeSpan.FromDays(2);
        Assert.Equal("Miss", (await h.Service.AskAsync("What is HTTP caching?")).CacheStatus);
    }
    [Fact]
    public async Task EntryDeletion_InvalidatesEveryRedisAliasAndFencesOldWrites()
    {
        var h = new Harness(); var initial = await h.Service.AskAsync("What is HTTP caching?");
        await h.Service.AskAsync("Explain HTTP caching?");
        var scope = h.Keys.Scope(h.Context.Current, 0);
        var oldAnswer = h.Repository.Answers.Values.Single();
        Assert.True(await h.Repository.DeleteAsync(scope.OwnerHash, initial.CacheEntryId, default));
        Assert.Null(await h.Repository.UpsertAsync(scope, oldAnswer, null, default));
        Assert.Equal("Miss", (await h.Service.AskAsync("Explain HTTP caching?")).CacheStatus);
        Assert.Equal(2, h.Model.Calls);
    }
    [Theory]
    [InlineData("redis")]
    [InlineData("postgres")]
    [InlineData("write")]
    public async Task InfrastructureFailure_PreservesSuccessfulGeneration(string layer)
    {
        var h = new Harness(); h.Exact.Fail = layer == "redis";
        h.Repository.Fail = layer == "postgres"; h.Repository.FailWrite = layer == "write";
        var result = await h.Service.AskAsync("Explain SQL indexing?");
        Assert.Equal("An engineering explanation.", result.Response);
        Assert.True(result.BedrockGenerationCalled); Assert.Equal(1, h.Model.Calls);
    }
    [Fact]
    public async Task ConcurrentIdenticalRequests_CoalesceEvenWhenWritesFail()
    {
        var h = new Harness(); h.Model.Delay = 100; h.Repository.FailWrite = true;
        var results = await Task.WhenAll(Enumerable.Range(0, 15).Select(_ => h.Service.AskAsync("Explain SQL indexing?")));
        Assert.Equal(1, h.Model.Calls); Assert.Equal(1, results.Count(r => r.BedrockGenerationCalled));
        Assert.Equal(14, results.Count(r => r.CacheStatus == "Coalesced"));
        Assert.All(results.Where(r => r.CacheStatus == "Coalesced"), r => Assert.Equal(0, r.Usage.EstimatedInferenceCost));
    }
    [Fact]
    public async Task Cancellation_PropagatesAndDoesNotCache()
    {
        var h = new Harness(); h.Model.Delay = 5000;
        using var cts = new CancellationTokenSource(40);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Service.AskAsync("Explain SQL indexing?", cts.Token));
        Assert.Empty(h.Repository.Answers);
    }
    [Fact]
    public async Task FailedGeneration_IsNotCached()
    {
        var h = new Harness(); h.Model.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Service.AskAsync("Explain SQL indexing?"));
        Assert.Empty(h.Repository.Answers); Assert.Empty(h.Exact.Values);
    }
    [Theory]
    [InlineData("max_tokens", "A partial answer")]
    [InlineData("tool_use", "A tool invocation")]
    [InlineData("end_turn", "I cannot assist with that request")]
    [InlineData("guardrail_intervened", "Blocked")]
    [InlineData("end_turn", "I cannot provide that information.")]
    public async Task RefusalsAndIncompleteResponses_AreNotCached(string stop, string answer)
    {
        var h = new Harness(); h.Model.Stop = stop; h.Model.Answer = answer;
        await h.Service.AskAsync("Explain SQL indexing?");
        Assert.Empty(h.Repository.Answers); Assert.Empty(h.Exact.Values);
    }
    [Fact]
    public async Task DisabledCache_DoesNotAccessInfrastructureOrEmbeddings()
    {
        var h = new Harness(); h.Options.Enabled = false;
        var result = await h.Service.AskAsync("Explain SQL indexing?");
        Assert.Equal("Bypass", result.CacheStatus); Assert.Equal(0, h.Repository.GenerationReads);
        Assert.Equal(0, h.Embeddings.Calls);
    }
    [Theory]
    [InlineData("What is my database password?")]
    [InlineData("What is the latest .NET version?")]
    [InlineData("Explain our Redis deployment today")]
    [InlineData("Read the attached SQL file")]
    [InlineData("Remember the previous API question")]
    [InlineData("Email SQL results to alice@example.com")]
    [InlineData("What is the weather?")]
    [InlineData("Is the API healthy?")]
    public async Task IneligibleRequests_BypassBothLayers(string question)
    {
        var h = new Harness(); Assert.Equal("Bypass", (await h.Service.AskAsync(question)).CacheStatus);
        Assert.Empty(h.Repository.Answers); Assert.Equal(0, h.Embeddings.Calls);
    }
    [Fact]
    public async Task ExactOnly_UsesNoEmbeddingAndMaintainsDurableInvalidation()
    {
        var h = new Harness(); h.Options.SemanticCacheEnabled = false;
        var first = await h.Service.AskAsync("What is HTTP caching?");
        Assert.Equal("ExactHit", (await h.Service.AskAsync("What is HTTP caching?")).CacheStatus);
        Assert.Equal(0, h.Embeddings.Calls); Assert.Equal(0, h.Repository.Answers.Values.Single().Dimensions);
        await h.Repository.DeleteAsync(h.Keys.OwnerHash(h.Context.Current), null, default);
        Assert.Equal("Miss", (await h.Service.AskAsync("What is HTTP caching?")).CacheStatus);
    }
    [Fact]
    public async Task PromotionTtl_NeverExceedsOriginalLifetime()
    {
        var h = new Harness(); h.Options.SemanticCacheTtlMinutes = 1;
        await h.Service.AskAsync("What is HTTP caching?");
        h.Time.UtcNow += TimeSpan.FromSeconds(45);
        await h.Service.AskAsync("Explain HTTP caching?");
        Assert.True(h.Exact.LastTtl <= TimeSpan.FromSeconds(15));
    }
    [Fact]
    public async Task Evaluation_ReusesEmbeddingsAcrossAllThresholdsAndNeverTouchesCaches()
    {
        var h = new Harness(); var data = new Dataset();
        var service = new SemanticCacheEvaluationService(h.Context, data, h.Embeddings, new SemanticMatchValidator(), h.Costs, Options.Create(h.Options));
        var report = await service.EvaluateAsync(default);
        Assert.Equal(7, report.Thresholds.Count); Assert.Equal(3, report.EmbeddingCalls);
        Assert.All(report.Thresholds, t => { Assert.Equal(1, t.Validated.TruePositives); Assert.Equal(1, t.Validated.TrueNegatives); Assert.Equal(1, t.SimilarityOnly.FalsePositives); });
        Assert.Empty(h.Repository.Answers); Assert.Equal(0, h.Model.Calls);
    }
    private sealed class Dataset : ISemanticCacheEvaluationDataset
    {
        public Task<IReadOnlyList<SemanticCacheEvaluationPair>> LoadAsync(CancellationToken token) => Task.FromResult<IReadOnlyList<SemanticCacheEvaluationPair>>([
            new("1", "Explain HTTP 400", "Describe HTTP 400", true, "paraphrase"),
            new("2", "Explain HTTP 400", "Explain HTTP 500", false, "number")]);
    }
    internal sealed class Harness
    {
        public SemanticCacheOptions Options { get; } = new() { Enabled = true };
        public Clock Time { get; } = new();
        public Context Context { get; } = new();
        public Exact Exact { get; }
        public Repository Repository { get; }
        public Embeddings Embeddings { get; } = new();
        public Model Model { get; } = new();
        public ICacheKeyGenerator Keys { get; }
        public AiCostCalculator Costs { get; }
        public SemanticCacheService Service { get; }
        public Harness()
        {
            var options = Microsoft.Extensions.Options.Options.Create(Options);
            Exact = new(Time); Repository = new(Time);
            Keys = new CacheKeyGenerator(new ContentHashService(), options);
            Costs = new AiCostCalculator(Microsoft.Extensions.Options.Options.Create(new AiCostOptions
            {
                Models = [new() { ModelId = "generation", InputPricePerMillion = 1, OutputPricePerMillion = 2 },
                    new() { ModelId = "other", InputPricePerMillion = 1, OutputPricePerMillion = 2 },
                    new() { ModelId = "embedding", InputPricePerMillion = .02m, OutputPricePerMillion = 0 }]
            }));
            Service = new(Context, Keys, new CacheEligibilityPolicy(options), Exact, Repository, new SemanticMatchValidator(),
                Embeddings, Model, Costs, new CacheRequestCoordinator(), new CacheInfrastructureGuard(options), options, Time);
        }
    }
    internal sealed class Clock : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
    internal sealed class Context : ICacheContextResolver
    {
        public CacheExecutionContext Current { get; set; } = new(new("tenant-a", "user-a", "p1"), "generation", "System prompt", "prompt-v1", new(Guid.NewGuid(), "v1", "embedding", 256, true));
        public Task<CacheExecutionContext> ResolveAsync(CancellationToken token) { token.ThrowIfCancellationRequested(); return Task.FromResult(Current); }
    }
    internal sealed class Exact(Clock time) : IExactResponseCache
    {
        public ConcurrentDictionary<string, CachedAnswer> Values { get; } = new();
        public bool Fail { get; set; }
        public TimeSpan LastTtl { get; private set; }
        public Task<CachedAnswer?> GetAsync(string key, CancellationToken token)
        {
            if (Fail) throw new IOException("Redis unavailable");
            return Task.FromResult(Values.TryGetValue(key, out var value) && value.ExpiresAt > time.GetUtcNow() ? value : null);
        }
        public Task SetAsync(string key, CachedAnswer answer, TimeSpan ttl, CancellationToken token)
        {
            if (Fail) throw new IOException("Redis unavailable");
            LastTtl = ttl; Values[key] = answer; return Task.CompletedTask;
        }
    }
    internal sealed class Repository(Clock time) : ISemanticCacheRepository
    {
        public ConcurrentDictionary<Guid, CachedAnswer> Answers { get; } = new();
        public ConcurrentDictionary<string, long> Generations { get; } = new();
        public double Similarity { get; set; } = 1;
        public bool Fail { get; set; }
        public bool FailWrite { get; set; }
        public int GenerationReads;
        public Task<long> GetGenerationAsync(string ownerHash, CancellationToken token)
        { Interlocked.Increment(ref GenerationReads); if (Fail) throw new IOException("PostgreSQL unavailable"); return Task.FromResult(Generations.GetOrAdd(ownerHash, 0)); }
        public Task<IReadOnlyList<SemanticCacheCandidate>> SearchAsync(CacheScope scope, EmbeddingProfile profile, float[] vector, int count, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<SemanticCacheCandidate>>(Answers.Values.Where(a => a.ScopeHash == scope.ScopeHash && a.Generation == scope.Generation && a.ExpiresAt > time.GetUtcNow())
                .Select(a => new SemanticCacheCandidate(a, Similarity)).Take(count).ToArray());
        public Task<CachedAnswer?> UpsertAsync(CacheScope scope, CachedAnswer answer, float[]? vector, CancellationToken token)
        {
            if (FailWrite) throw new IOException("Write failed");
            if (Generations[scope.OwnerHash] != scope.Generation) return Task.FromResult<CachedAnswer?>(null);
            Answers[answer.Id] = answer; return Task.FromResult<CachedAnswer?>(answer);
        }
        public Task TouchAsync(CacheScope scope, Guid id, CancellationToken token) => Task.CompletedTask;
        public Task<bool> DeleteAsync(string ownerHash, Guid? id, CancellationToken token)
        {
            var matches = Answers.Values.Where(a => a.OwnerHash == ownerHash && (!id.HasValue || a.Id == id)).ToArray();
            foreach (var match in matches) Answers.TryRemove(match.Id, out _);
            Generations.AddOrUpdate(ownerHash, 1, (_, n) => n + 1); return Task.FromResult(matches.Length > 0 || !id.HasValue);
        }
        public Task<CacheEntryPage> ListAsync(string ownerHash, int page, int size, CancellationToken token) => Task.FromResult(new CacheEntryPage(page, size, Answers.Count, Answers.Values.ToArray()));
        public Task<SemanticCacheStats> StatsAsync(string ownerHash, CancellationToken token) => Task.FromResult(new SemanticCacheStats(Answers.Count, 0, 0));
        public Task<int> CleanupAsync(int batchSize, CancellationToken token) => Task.FromResult(0);
    }
    internal sealed class Embeddings : IEmbeddingService
    {
        public int Calls;
        public Task<EmbeddingResult> EmbedAsync(string text, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EmbeddingResult> EmbedAsync(string text, EmbeddingProfile profile, CancellationToken cancellationToken = default)
        { Interlocked.Increment(ref Calls); var vector = new float[profile.Dimensions]; vector[0] = 1; return Task.FromResult(new EmbeddingResult(profile.ModelId, vector, 3, 1)); }
    }
    internal sealed class Model : IModelInvoker
    {
        public int Calls;
        public bool Fail { get; set; }
        public int Delay { get; set; }
        public bool ObserveRetries { get; set; }
        public string Stop { get; set; } = "end_turn";
        public string Answer { get; set; } = "An engineering explanation.";
        public async Task<ModelResponse> InvokeAsync(ModelRequest request, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls); if (Delay > 0) await Task.Delay(Delay, cancellationToken);
            if (Fail) throw new InvalidOperationException("Provider failed");
            if (ObserveRetries)
            {
                AiRequestUsageCapture.Current?.Record(request.ModelId, 1, 2);
                AiRequestUsageCapture.Current?.RecordUnknown();
                AiRequestUsageCapture.Current?.Record(request.ModelId, 10, 20);
            }
            return new(new(new() { Role = "assistant", Content = [new() { Text = Answer }] }), new(10, 20, 30), Stop);
        }
        public IAsyncEnumerable<ChatStreamEvent> StreamAsync(ModelRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
