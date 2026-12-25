namespace EngineeringIntelligence.AI.Core;

public sealed record RoutedChatResponse(
    string Answer,
    string SelectedModel,
    string ExecutedModel,
    RequestComplexity Complexity,
    RoutingStrategy Strategy,
    bool FallbackUsed,
    string RoutingReason,
    long DurationMs,
    bool Simulated);
