using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed record RagRequest(
    string Question,
    int TopK = 5,
    MetadataFilter? Filters = null,
    bool UseReranking = false);
