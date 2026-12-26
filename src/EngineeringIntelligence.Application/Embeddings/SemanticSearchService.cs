using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class SemanticSearchService(
    IEmbeddingService embeddingService,
    IVectorStore vectorStore,
    ILogger<SemanticSearchService> logger) : ISemanticSearchService
{
    public async Task IndexAsync(IndexDocumentRequest request, CancellationToken cancellationToken)
    {
        var text = $"{request.Title}\n{request.Content}";
        var embedding = await embeddingService.EmbedAsync(text, cancellationToken);
        var document = new VectorDocument(request.Id, request.Title, request.Content, embedding.Embedding);
        await vectorStore.UpsertAsync(document, cancellationToken);
        logger.LogInformation("Indexed document {DocumentId} with {Dimensions} dimensions", request.Id, embedding.Dimensions);
    }

    public async Task<SemanticSearchResponse> SearchAsync(SemanticSearchRequest request, CancellationToken cancellationToken)
    {
        var embedding = await embeddingService.EmbedAsync(request.Query, cancellationToken);
        var results = await vectorStore.SearchAsync(embedding.Embedding, request.TopK, request.MinimumScore, cancellationToken);
        var totalDocuments = await vectorStore.CountAsync(cancellationToken);
        logger.LogInformation("Semantic search returned {ResultCount} of {TotalDocuments} documents", results.Count, totalDocuments);
        return new SemanticSearchResponse(request.Query, totalDocuments, results.Count, results);
    }
}
