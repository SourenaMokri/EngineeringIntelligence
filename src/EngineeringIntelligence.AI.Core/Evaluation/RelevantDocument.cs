using System.Text.Json.Serialization;

namespace EngineeringIntelligence.AI.Core;

public sealed record RelevantDocument(
    [property: JsonRequired] string DocumentId,
    [property: JsonRequired] int Relevance);
