namespace EngineeringIntelligence.Application;

public sealed record RagResponse(string Answer)
{
    public IReadOnlyList<RagSource> Sources { get; init; } = [];
}
