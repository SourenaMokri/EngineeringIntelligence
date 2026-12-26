namespace EngineeringIntelligence.Application;

public sealed record SemanticSearchRequest(
    string Query,
    int TopK = 3,
    double? MinimumScore = null);
