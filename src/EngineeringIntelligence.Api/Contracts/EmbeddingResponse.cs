namespace EngineeringIntelligence.Api.Contracts;

public sealed record EmbeddingResponse(string ModelId, int Dimensions, int InputTokens, long DurationMs, float[] Embedding);
