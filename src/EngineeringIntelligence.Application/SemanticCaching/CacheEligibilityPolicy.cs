using System.Text.RegularExpressions;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class CacheEligibilityPolicy(IOptions<SemanticCacheOptions> options) : ICacheEligibilityPolicy
{
    private static readonly Regex SensitiveOrDynamic = new(
        @"\b(my|our|your|me|us|customer|patient|employee|password|secret|token|credential|private|confidential|email|phone|address|account|ssn|salary|medical|personal|today|currently|current|latest|now|yesterday|tomorrow|weather|price|stock|incident|deployment|attached|attachment|upload|conversation|previous|remember|execute|run|invoke|tool)\b|\b(is|are)\b.*\b(up|down|healthy|running|available|online|offline)\b|@|https?://|\b\d{6,}\b|\b(?:\d{1,3}\.){3}\d{1,3}\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Engineering = new(
        @"\b(http|https|api|rest|sql|database|postgresql|postgres|redis|cache|caching|index|indexes|indexing|transaction|deadlock|mutex|semaphore|thread|async|await|concurrency|distributed|idempotency|retry|retries|circuit|docker|container|kubernetes|algorithm|queue|stack|heap|memory|garbage|solid|dependency|injection|testing|unit|integration|tcp|udp|dns|tls|encryption|serialization|json|xml|dotnet|aspnet|framework|microservice|microservices|latency|throughput|load|balancing|hash|hashing|vector|embedding|cosine|software|engineering)\b|\.net|asp\.net",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    public bool CanCacheQuestion(string question, CacheExecutionContext context) =>
        context.UseCase == "general-engineering-knowledge" && context.Language == "en"
        && question.Length <= options.Value.MaxQuestionLength && !SensitiveOrDynamic.IsMatch(question)
        && Engineering.IsMatch(question) && !question.Contains('\n') && !question.Contains('`');
    public bool CanCacheResponse(string response, ModelResponse result) =>
        !string.IsNullOrWhiteSpace(response) && response.Length <= options.Value.MaxResponseLength
        && result.StopReason is "end_turn" or "stop_sequence"
        && result.Usage is { InputTokens: >= 0, OutputTokens: >= 0 }
        && result.Output?.Message.Content.All(c => c.ToolUse is null && c.ToolResult is null) == true
        && !Regex.IsMatch(response, @"\b((cannot|can't|unable to) (assist|help|provide|answer|determine)|i refuse|i apologize|i'm sorry|i don't know|do not have access|don't have access|as an ai)\b", RegexOptions.IgnoreCase)
        && !Regex.IsMatch(response, @"\b(password|secret key|api key|access token|confidential)\b|[\w.+-]+@[\w.-]+\.[a-z]{2,}", RegexOptions.IgnoreCase);
}
