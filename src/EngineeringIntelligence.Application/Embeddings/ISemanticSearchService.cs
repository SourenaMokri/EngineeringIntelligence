namespace EngineeringIntelligence.Application;

public interface ISemanticSearchService
{
    Task IndexAsync(
        IndexDocumentRequest request,
        CancellationToken cancellationToken);

    Task<SemanticSearchResponse> SearchAsync(
        SemanticSearchRequest request,
        CancellationToken cancellationToken);
}
