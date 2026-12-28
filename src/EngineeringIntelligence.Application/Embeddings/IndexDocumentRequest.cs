using System.Text.Json.Serialization;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record IndexDocumentRequest(
    string Id,
    string Title,
    string Content,
    DocumentMetadata? Metadata = null);
