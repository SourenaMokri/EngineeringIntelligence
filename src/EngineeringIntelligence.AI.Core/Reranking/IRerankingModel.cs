namespace EngineeringIntelligence.AI.Core;

public interface IRerankingModel
{
    Task<string> GenerateAsync(
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken);
}
