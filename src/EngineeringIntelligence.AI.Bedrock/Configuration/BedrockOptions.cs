namespace EngineeringIntelligence.AI.Bedrock;

public sealed class BedrockOptions
{
    public const string SectionName = "Bedrock";

    public string Region { get; set; } = string.Empty;

    public string ChatModel { get; set; } = string.Empty;

    public string EmbeddingModel { get; set; } = "amazon.titan-embed-text-v2:0";

    public int EmbeddingDimensions { get; set; } = 1024;

    public bool NormalizeEmbeddings { get; set; } = true;
}
