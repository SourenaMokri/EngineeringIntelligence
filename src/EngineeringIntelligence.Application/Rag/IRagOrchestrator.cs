namespace EngineeringIntelligence.Application;

public interface IRagOrchestrator
{
    Task<RagResponse> AskAsync(RagRequest request, CancellationToken cancellationToken = default);
}
