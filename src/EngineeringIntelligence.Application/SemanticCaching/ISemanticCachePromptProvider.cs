namespace EngineeringIntelligence.Application;

public interface ISemanticCachePromptProvider
{
    Task<(string Prompt, string Version)> GetAsync(CancellationToken token);
}
