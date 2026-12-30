namespace EngineeringIntelligence.AI.Core;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<EmbeddingVersionStatus>))]
public enum EmbeddingVersionStatus
{
    Draft,
    Building,
    Ready,
    Active,
    Retired,
    Failed
}
