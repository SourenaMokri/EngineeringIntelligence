using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed record RagRequest(
    string Question,
    int TopK = 5,
    MetadataFilter? Filters = null,
    bool UseReranking = true,
    bool IncludeSources = true)
{
    // Keep the Section 4.1 name as an alias for existing callers.
    public bool EnableReranking { get => UseReranking; init => UseReranking = value; }
}

public sealed class RagValidationException(string message) : Exception(message);
