namespace EngineeringIntelligence.AI.Core;

public sealed record AiSimulationResult(
    string Scenario,
    string Result,
    int PrimaryAttempts,
    int FallbackAttempts,
    long ElapsedMilliseconds);
