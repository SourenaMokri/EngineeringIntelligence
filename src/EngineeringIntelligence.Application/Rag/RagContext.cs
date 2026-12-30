namespace EngineeringIntelligence.Application;

public sealed record RagContext
{
    public string Content { get; init; } = "";
    public IReadOnlyList<RagEvidence> Evidence { get; init; } = [];
}
