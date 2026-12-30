using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Api.Contracts;

public sealed record CalculateMetricsRequest(
    int TopK,
    IReadOnlyList<string> RetrievedDocumentIds,
    IReadOnlyList<RelevantDocument> RelevantDocuments);
