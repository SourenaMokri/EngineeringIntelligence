namespace EngineeringIntelligence.Application;

public interface IEmbeddingComparisonService
{
    Task<CompareEmbeddingsResponse> CompareAsync(
        string text1,
        string text2,
        CancellationToken cancellationToken);
}
