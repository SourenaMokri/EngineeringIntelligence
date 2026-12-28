namespace EngineeringIntelligence.AI.Core;

public sealed record SemanticSearchResult(
    string Id,
    string Title,
    string Content,
    double Score,
    DocumentMetadata? Metadata = null);
