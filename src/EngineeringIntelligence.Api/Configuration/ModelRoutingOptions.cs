namespace EngineeringIntelligence.Api.Configuration;

public sealed class ModelRoutingOptions
{
    public bool SimulationMode { get; set; } = true;

    public int TotalTimeoutSeconds { get; set; } = 45;

    public List<ModelDefinition> Models { get; set; } = [];
}
