namespace EngineeringIntelligence.Application;

public interface IDocumentIngestionPipeline
{
    // Implementations must resolve tenant scope from the trusted ITenantContext.
    Task IngestAsync(RagIngestionRequest request, CancellationToken cancellationToken = default);
}
