namespace EngineeringIntelligence.Application;

public sealed record IndexDocumentRequest(
    string Id,
    string Title,
    string Content);
