namespace EngineeringIntelligence.Api.Configuration;

public sealed class ModelDefinition
{
    public string Name { get; set; } = string.Empty;

    public string ModelId { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public int QualityTier { get; set; }

    public int CostRank { get; set; }

    public int LatencyRank { get; set; }

    public bool SupportsTools { get; set; }

    public bool SupportsImages { get; set; }

    public bool SupportsStreaming { get; set; }
}
