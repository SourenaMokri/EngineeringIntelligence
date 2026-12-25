namespace EngineeringIntelligence.Api.Configuration;

public sealed class BedrockOptions
{
    public const string SectionName = "Bedrock";

    public string Region { get; set; } = string.Empty;

    public string ChatModel { get; set; } = string.Empty;
}
