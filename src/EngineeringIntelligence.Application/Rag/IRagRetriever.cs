namespace EngineeringIntelligence.Application;

public interface IRagRetriever
{
    // Implementations must resolve tenant scope from the trusted ITenantContext.
    Task<IReadOnlyList<RagEvidence>> RetrieveAsync(
        RagRetrievalRequest request, CancellationToken cancellationToken = default);
}
