using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Services;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class AiUsageLedgerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reserve_RejectsCostBeyondPeriodBudget(bool monthly)
    {
        var ledger = CreateLedger(monthly ? 1m : 0.0001m, monthly ? 0.0001m : 1m);
        ledger.Reserve("model", 0);

        var exception = Assert.Throws<AiBudgetExceededException>(() =>
            ledger.Reserve("model", 0));

        Assert.Equal(monthly ? "monthly" : "daily", exception.Period);
        Assert.Equal(0m, exception.RemainingUsd);
        Assert.Equal(0.0001m, exception.RequestedCostUsd);
        Assert.Single(ledger.GetRecords());
    }

    [Fact]
    public void Complete_ReplacesReservationWithActualCost()
    {
        var ledger = CreateLedger();
        var id = ledger.Reserve("MODEL", 0);
        ledger.Complete(id, 20, 10);
        ledger.MarkUnknown(id);

        var summary = ledger.GetReport().Daily;
        Assert.Equal(1, summary.CompletedCount);
        Assert.Equal(0, summary.UnknownCount);
        Assert.Equal(20, summary.InputTokens);
        Assert.Equal(10, summary.OutputTokens);
        Assert.Equal(0.00003m, summary.ActualCostUsd);
        Assert.Equal(0m, summary.ReservedCostUsd);
        Assert.Equal(0.00003m, summary.CommittedCostUsd);
        Assert.Equal(0.99997m, summary.RemainingBudgetUsd);
    }

    [Fact]
    public void MarkUnknown_RetainsCommittedReservation()
    {
        var ledger = CreateLedger();
        ledger.MarkUnknown(ledger.Reserve("model", 0));

        var summary = ledger.GetReport().Daily;
        Assert.Equal(1, summary.UnknownCount);
        Assert.Equal(0.0001m, summary.ReservedCostUsd);
        Assert.Equal(0.0001m, summary.CommittedCostUsd);
        Assert.Equal(0m, summary.ActualCostUsd);
    }

    [Fact]
    public void Reserve_SimulationHasSeparateBudgetAndRecords()
    {
        var ledger = CreateLedger(0.0001m, 0.0001m);
        ledger.Reserve("model", 0);
        ledger.Reserve("model", 0, simulated: true);

        Assert.Single(ledger.GetRecords());
        Assert.Single(ledger.GetRecords(simulated: true));
        Assert.False(ledger.GetReport().Simulated);
        Assert.True(ledger.GetReport(simulated: true).Simulated);
        Assert.Equal(1, ledger.GetReport().Daily.AttemptCount);
        Assert.Equal(1, ledger.GetReport(simulated: true).Daily.AttemptCount);
    }

    [Fact]
    public void Reserve_ConcurrentRequests_CannotOverbookBudget()
    {
        var ledger = CreateLedger(0.0001m, 0.0001m);
        var accepted = 0;

        Parallel.For(0, 20, _ =>
        {
            try
            {
                ledger.Reserve("model", 0);
                Interlocked.Increment(ref accepted);
            }
            catch (AiBudgetExceededException)
            {
            }
        });

        Assert.Equal(1, accepted);
        Assert.Single(ledger.GetRecords());
    }

    private static AiUsageLedger CreateLedger(decimal daily = 1m, decimal monthly = 1m)
    {
        var options = Options.Create(new AiCostOptions
        {
            DailyBudgetUsd = daily,
            MonthlyBudgetUsd = monthly,
            Models =
            [
                new ModelPricing
                {
                    ModelId = "model",
                    InputPricePerMillion = 1m,
                    OutputPricePerMillion = 1m,
                    InputReservationTokens = 100
                }
            ]
        });

        return new AiUsageLedger(options, new AiCostCalculator(options));
    }
}
