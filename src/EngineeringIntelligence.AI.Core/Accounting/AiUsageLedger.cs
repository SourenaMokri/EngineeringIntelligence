using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.AI.Core;

public sealed class AiUsageLedger(
    IOptions<AiCostOptions> options,
    AiCostCalculator calculator)
{
    private readonly AiCostOptions _options = options.Value;

    private readonly object _lock = new();

    private readonly Dictionary<Guid, AiUsageRecord> _records = new();

    public Guid Reserve(
        string modelId,
        int maxOutputTokens,
        bool simulated = false)
    {
        var estimatedCost = calculator.EstimateMaximumCost(
            modelId,
            maxOutputTokens);

        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow;

            var daily = GetPeriodRecords(
                now, monthly: false, simulated: simulated);

            var monthly = GetPeriodRecords(
                now, monthly: true, simulated: simulated);

            CheckBudget(
                "daily",
                _options.DailyBudgetUsd,
                daily,
                estimatedCost,
                simulated);

            CheckBudget(
                "monthly",
                _options.MonthlyBudgetUsd,
                monthly,
                estimatedCost,
                simulated);

            var id = Guid.NewGuid();

            _records.Add(id, new AiUsageRecord(
                Id: id,
                ModelId: modelId,
                StartedAt: now,
                InputTokens: null,
                OutputTokens: null,
                ReservedCostUsd: estimatedCost,
                ActualCostUsd: null,
                Status: "reserved",
                Simulated: simulated));

            return id;
        }
    }

    public void Complete(
        Guid id,
        int inputTokens,
        int outputTokens)
    {
        lock (_lock)
        {
            var record = _records[id];
            if (record.Status == "completed") return;

            var actualCost = calculator.Calculate(
                record.ModelId,
                inputTokens,
                outputTokens);

            _records[id] = record with
            {
                InputTokens = inputTokens,
                OutputTokens = outputTokens,
                ActualCostUsd = actualCost,
                Status = "completed"
            };
            AiTelemetry.RecordUsage(record.ModelId, inputTokens, outputTokens, actualCost, record.Simulated);
        }
    }

    public void MarkUnknown(Guid id)
    {
        lock (_lock)
        {
            var record = _records[id];

            if (record.Status == "reserved")
            {
                _records[id] = record with
                {
                    Status = "unknown"
                };
            }
        }
    }

    public AiUsageReport GetReport(bool simulated = false)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow;

            return new AiUsageReport(
                now,
                simulated,
                Summarise(
                    GetPeriodRecords(now, false, simulated),
                    _options.DailyBudgetUsd),
                Summarise(
                    GetPeriodRecords(now, true, simulated),
                    _options.MonthlyBudgetUsd));
        }
    }

    public IReadOnlyList<AiUsageRecord> GetRecords(
        bool simulated = false,
        int limit = 100)
    {
        lock (_lock)
        {
            return _records.Values
                .Where(x => x.Simulated == simulated)
                .OrderByDescending(x => x.StartedAt)
                .Take(Math.Clamp(limit, 1, 1000))
                .ToArray();
        }
    }

    private AiUsageRecord[] GetPeriodRecords(
        DateTimeOffset now,
        bool monthly,
        bool simulated)
    {
        return _records.Values
            .Where(x =>
                x.Simulated == simulated &&
                x.StartedAt.Year == now.Year &&
                x.StartedAt.Month == now.Month &&
                (monthly || x.StartedAt.Day == now.Day))
            .ToArray();
    }

    private static decimal GetCommittedCost(
        IEnumerable<AiUsageRecord> records)
    {
        return records.Sum(x =>
            x.ActualCostUsd ?? x.ReservedCostUsd);
    }

    private static void CheckBudget(
        string period,
        decimal budget,
        IEnumerable<AiUsageRecord> records,
        decimal estimatedCost,
        bool simulated)
    {
        var remaining = budget - GetCommittedCost(records);

        if (estimatedCost > remaining)
        {
            throw new AiBudgetExceededException(
                period,
                budget,
                Math.Max(0, remaining),
                estimatedCost,
                simulated);
        }
    }

    private static AiUsageSummary Summarise(
        AiUsageRecord[] records,
        decimal budget)
    {
        var actual = records.Sum(
            x => x.ActualCostUsd ?? 0m);

        var reserved = records
            .Where(x => x.ActualCostUsd is null)
            .Sum(x => x.ReservedCostUsd);

        var committed = actual + reserved;

        return new AiUsageSummary(
            AttemptCount: records.Length,
            CompletedCount: records.Count(
                x => x.Status == "completed"),
            UnknownCount: records.Count(
                x => x.Status == "unknown"),
            InputTokens: records.Sum(
                x => (long)(x.InputTokens ?? 0)),
            OutputTokens: records.Sum(
                x => (long)(x.OutputTokens ?? 0)),
            ActualCostUsd: actual,
            ReservedCostUsd: reserved,
            CommittedCostUsd: committed,
            BudgetUsd: budget,
            RemainingBudgetUsd: Math.Max(
                0, budget - committed));
    }
}
