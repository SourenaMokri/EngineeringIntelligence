namespace EngineeringIntelligence.AI.Core;

public interface IReranker
{
    Task<IReadOnlyList<RerankedResult>> RerankAsync(
        string query,
        IReadOnlyList<RerankCandidate> candidates,
        CancellationToken cancellationToken = default);
}
