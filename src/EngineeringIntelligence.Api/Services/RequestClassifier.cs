using EngineeringIntelligence.Api.Contracts;

namespace EngineeringIntelligence.Api.Services;

public sealed class RequestClassifier
{
    private static readonly string[] HighComplexityKeywords =
    [
        "architecture",
        "root cause analysis",
        "design a system",
        "trade-off",
        "tradeoff",
        "distributed system",
        "security assessment",
        "migration strategy",
        "compare architectures",
        "technical strategy"
    ];

    private static readonly string[] MediumComplexityKeywords =
    [
        "analyse",
        "analyze",
        "compare",
        "incident",
        "investigate",
        "debug",
        "recommend",
        "evaluate",
        "performance issue"
    ];

    public RequestComplexity Classify(string message)
    {
        if (message.Length > 3000 ||
            ContainsKeyword(message, HighComplexityKeywords))
        {
            return RequestComplexity.High;
        }

        if (message.Length > 800 ||
            ContainsKeyword(message, MediumComplexityKeywords))
        {
            return RequestComplexity.Medium;
        }

        return RequestComplexity.Low;
    }

    private static bool ContainsKeyword(
        string message,
        string[] keywords)
    {
        return keywords.Any(keyword =>
            message.Contains(
                keyword,
                StringComparison.OrdinalIgnoreCase));
    }
}
