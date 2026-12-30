namespace EngineeringIntelligence.Application;

public interface IRagPromptBuilder
{
    Task<RagPrompt> BuildAsync(
        RagRequest request, RagContext context, CancellationToken cancellationToken = default);
}
