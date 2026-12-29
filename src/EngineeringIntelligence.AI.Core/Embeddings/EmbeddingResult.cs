namespace EngineeringIntelligence.AI.Core;

public sealed record EmbeddingResult(string ModelId, float[] Embedding, int InputTokens, long DurationMs)
{
    public int Dimensions => Embedding.Length;
}
