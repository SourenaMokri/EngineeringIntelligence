using System.Text.Json.Serialization;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SemanticSearchRequest(
    string Query,
    int TopK = 3,
    double? MinimumScore = null,
    MetadataFilter? Filters = null);
