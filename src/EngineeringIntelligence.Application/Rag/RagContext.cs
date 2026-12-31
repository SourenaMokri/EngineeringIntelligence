namespace EngineeringIntelligence.Application;

public sealed record RagContext
{
    public string Content { get; init; } = "";
    public string FormattedContext { get => Content; init => Content = value; }
    public int TokenCount { get; init; }
    public IReadOnlyList<RagEvidence> Evidence { get; init; } = [];
    public bool HasEvidence => Evidence.Count > 0 && !string.IsNullOrWhiteSpace(Content);
}
