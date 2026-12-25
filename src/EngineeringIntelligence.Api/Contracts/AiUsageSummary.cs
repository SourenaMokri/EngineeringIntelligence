namespace EngineeringIntelligence.Api.Contracts;

public sealed record AiUsageSummary(
    int AttemptCount,
    int CompletedCount,
    int UnknownCount,
    long InputTokens,
    long OutputTokens,
    decimal ActualCostUsd,
    decimal ReservedCostUsd,
    decimal CommittedCostUsd,
    decimal BudgetUsd,
    decimal RemainingBudgetUsd);
