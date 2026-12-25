namespace EngineeringIntelligence.Api.Contracts;

public sealed record AiSimulationResult(
    string Scenario,
    string Result,
    int PrimaryAttempts,
    int FallbackAttempts,
    long ElapsedMilliseconds);
