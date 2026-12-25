using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace EngineeringIntelligence.AI.Core;

public static class AiTelemetry
{
    public const string Name = "EngineeringIntelligence.AI";

    public static readonly ActivitySource ActivitySource =
        new(Name);

    public static readonly Meter Meter =
        new(Name);

    public static readonly Counter<long> Operations =
        Meter.CreateCounter<long>(
            "ai.operations");

    public static readonly Counter<long> Invocations =
        Meter.CreateCounter<long>("ai.invocations");

    public static readonly Counter<long> ModelCalls = Meter.CreateCounter<long>("ai.model.calls");
    public static readonly Counter<long> ModelFailures = Meter.CreateCounter<long>("ai.model.failures");
    public static readonly Histogram<double> ModelLatency = Meter.CreateHistogram<double>("ai.model.latency", unit: "ms");

    public static void RecordInvocation(string modelId, bool streaming)
        => Invocations.Add(1, new TagList { { "model_id", modelId }, { "streaming", streaming } });

    public static readonly Histogram<double> OperationDuration =
        Meter.CreateHistogram<double>(
            "ai.operation.duration",
            unit: "s");

    public static readonly Counter<long> InputTokens =
        Meter.CreateCounter<long>(
            "ai.tokens.input");

    public static readonly Counter<long> OutputTokens =
        Meter.CreateCounter<long>(
            "ai.tokens.output");

    public static readonly Counter<double> Cost =
        Meter.CreateCounter<double>(
            "ai.cost.usd");

    public static readonly Counter<long> Retries =
        Meter.CreateCounter<long>(
            "ai.retries");

    public static readonly Counter<long> Fallbacks =
        Meter.CreateCounter<long>(
            "ai.fallbacks");

    public static readonly Counter<long> BudgetRejections =
        Meter.CreateCounter<long>(
            "ai.budget.rejections");

    public static void RecordFallback(
        string primaryModelId,
        string fallbackModelId,
        bool simulated)
    {
        var tags = new TagList
        {
            { "primary_model", primaryModelId },
            { "fallback_model", fallbackModelId },
            { "simulated", simulated }
        };

        Fallbacks.Add(1, tags);

        Activity.Current?.AddEvent(
            new ActivityEvent(
                "ai.fallback",
                tags: new ActivityTagsCollection
                {
                    { "primary_model", primaryModelId },
                    { "fallback_model", fallbackModelId }
                }));
    }

    public static void RecordBudgetRejection(bool simulated)
    {
        BudgetRejections.Add(
            1,
            new KeyValuePair<string, object?>(
                "simulated",
                simulated));

        Activity.Current?.AddEvent(
            new ActivityEvent("ai.budget.rejected"));
    }

    public static void RecordRetry(
        string modelId,
        bool simulated,
        int attempt)
    {
        var tags = new TagList
        {
            { "model_id", modelId },
            { "simulated", simulated }
        };

        Retries.Add(1, tags);

        var activityTags = new ActivityTagsCollection
        {
            { "model_id", modelId },
            { "retry.attempt", attempt }
        };

        Activity.Current?.AddEvent(
            new ActivityEvent(
                "ai.retry",
                tags: activityTags));
    }

    public static void RecordUsage(
        string modelId,
        int? inputTokens,
        int? outputTokens,
        decimal? estimatedCostUsd,
        bool simulated)
    {
        var tags = new TagList
        {
            { "model_id", modelId },
            { "simulated", simulated }
        };

        if (inputTokens.HasValue)
        {
            InputTokens.Add(inputTokens.Value, tags);
        }

        if (outputTokens.HasValue)
        {
            OutputTokens.Add(outputTokens.Value, tags);
        }

        if (estimatedCostUsd.HasValue)
        {
            Cost.Add(
                (double)estimatedCostUsd.Value,
                tags);
        }

        Activity.Current?.SetTag(
            "gen_ai.usage.input_tokens",
            inputTokens);

        Activity.Current?.SetTag(
            "gen_ai.usage.output_tokens",
            outputTokens);

        Activity.Current?.SetTag(
            "ai.cost.estimated_usd",
            estimatedCostUsd.HasValue
                ? (double?)estimatedCostUsd.Value
                : null);
    }
}
