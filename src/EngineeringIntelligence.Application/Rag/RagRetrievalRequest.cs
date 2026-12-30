using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed record RagRetrievalRequest(
    string Query,
    int TopK = 5,
    MetadataFilter? Filters = null,
    bool UseReranking = false);
