namespace EngineeringIntelligence.Api.Services;

public sealed class AiBudgetExceededException(
    string period,
    decimal budget,
    decimal remaining,
    decimal requestedCost,
    bool simulated = false)
    : Exception($"AI {period} budget exceeded.")
{
    public string Period { get; } = period;

    public decimal BudgetUsd { get; } = budget;

    public decimal RemainingUsd { get; } = remaining;

    public decimal RequestedCostUsd { get; } = requestedCost;

    public bool Simulated { get; } = simulated;
}
