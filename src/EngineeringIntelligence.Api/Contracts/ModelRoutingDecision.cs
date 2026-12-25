using EngineeringIntelligence.Api.Configuration;

namespace EngineeringIntelligence.Api.Contracts;

public sealed record ModelRoutingDecision(
    RequestComplexity Complexity,
    RoutingStrategy Strategy,
    ModelDefinition SelectedModel,
    IReadOnlyList<ModelDefinition> FallbackModels,
    string Reason);
