namespace EngineeringIntelligence.AI.Core;

public sealed record ChatToolConfiguration(
    IReadOnlyList<ModelToolDefinition> Definitions,
    string SystemInstructions,
    string DefaultSystemInstructions = "");
