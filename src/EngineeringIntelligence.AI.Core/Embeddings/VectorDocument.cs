namespace EngineeringIntelligence.AI.Core;

public sealed record VectorDocument(
    string Id,
    string Title,
    string Content,
    float[] Embedding,
    string TenantId,
    DocumentMetadata? Metadata = null);
