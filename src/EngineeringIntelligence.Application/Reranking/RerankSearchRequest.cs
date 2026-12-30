using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class RerankSearchRequest
{
    [Required]
    [StringLength(2000, MinimumLength = 1)]
    public string Query { get; init; } = string.Empty;

    [Range(1, 20)]
    public int CandidateCount { get; init; } = 10;

    [Range(1, 20)]
    public int TopK { get; init; } = 3;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    [EnumDataType(typeof(RerankerType))]
    public RerankerType Reranker { get; init; } = RerankerType.Keyword;
}
