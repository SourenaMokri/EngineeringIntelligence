using System.Diagnostics;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class SemanticSearchService(
    IEmbeddingService embeddingService,
    IVectorStore vectorStore,
    ITenantContext tenantContext,
    ILogger<SemanticSearchService> logger) : ISemanticSearchService
{
    public async Task IndexAsync(IndexDocumentRequest request, CancellationToken cancellationToken)
    {
        MetadataJson.Validate(request.Metadata);
        var tenantId = tenantContext.TenantId;
        var text = $"{request.Title}\n{request.Content}";
        var metadata = DocumentIdentifiers.Enrich(request.Metadata, text);
        var embedding = await embeddingService.EmbedAsync(text, cancellationToken);
        var document = new VectorDocument(request.Id, request.Title, request.Content, embedding.Embedding, tenantId, metadata);
        await vectorStore.UpsertAsync(document, cancellationToken);
        logger.LogInformation("Indexed document {DocumentId} with {Dimensions} dimensions", request.Id, embedding.Dimensions);
    }

    public async Task<SemanticSearchResponse> SearchAsync(SemanticSearchRequest request, CancellationToken cancellationToken)
    {
        MetadataJson.ValidateFilters(request.Filters);
        _ = tenantContext.TenantId; // Resolve the trusted tenant before incurring provider usage.
        using var activity = AiTelemetry.ActivitySource.StartActivity("ai.semantic.search");
        activity?.SetTag("vector.filters.applied", request.Filters?.CountActiveFilters() > 0);
        activity?.SetTag("vector.filters.count", request.Filters?.CountActiveFilters() ?? 0);
        activity?.SetTag("vector.top_k", request.TopK);
        var started = Stopwatch.GetTimestamp();
        EmbeddingResult embedding;
        try
        {
            embedding = await embeddingService.EmbedAsync(request.Query, cancellationToken);
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            activity?.SetTag("error.type", exception.GetType().Name);
            throw;
        }
        finally
        {
            activity?.SetTag("ai.embedding.duration_ms", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        var results = await vectorStore.SearchAsync(embedding.Embedding, request.TopK, request.MinimumScore, cancellationToken, request.Filters);
        activity?.SetTag("vector.results.count", results.Count);
        var totalDocuments = await vectorStore.CountAsync(cancellationToken);
        logger.LogInformation("Semantic search returned {ResultCount} of {TotalDocuments} documents", results.Count, totalDocuments);
        return new SemanticSearchResponse(request.Query, totalDocuments, results.Count, results);
    }
}
