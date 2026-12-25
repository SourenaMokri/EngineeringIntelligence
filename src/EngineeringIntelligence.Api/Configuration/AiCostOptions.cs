namespace EngineeringIntelligence.Api.Configuration;

public sealed class AiCostOptions
{
    public decimal DailyBudgetUsd { get; set; } = 0.10m;

    public decimal MonthlyBudgetUsd { get; set; } = 2.00m;

    public int DefaultMaxOutputTokens { get; set; } = 1000;

    public List<ModelPricing> Models { get; set; } = [];
}
