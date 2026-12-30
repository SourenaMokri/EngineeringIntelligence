namespace EngineeringIntelligence.Application;

public sealed record RagPrompt(PromptTemplate Template)
{
    public IReadOnlyList<RagEvidence> Evidence { get; init; } = [];
}
