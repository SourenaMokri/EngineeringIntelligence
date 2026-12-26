using System.Text.Json.Serialization;

namespace EngineeringIntelligence.AI.Bedrock;

internal sealed class TitanEmbeddingResponse
{
    [JsonPropertyName("embedding")]
    public float[] Embedding { get; init; } = [];

    [JsonPropertyName("inputTextTokenCount")]
    public int InputTextTokenCount { get; init; }
}
