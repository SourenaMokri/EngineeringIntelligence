using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record HybridSearchRequest(
    [Required, StringLength(2000, MinimumLength = 1)] string Query,
    [Range(1, 20)] int TopK = 5,
    MetadataFilter? Filters = null,
    bool IncludeDiagnostics = false);
