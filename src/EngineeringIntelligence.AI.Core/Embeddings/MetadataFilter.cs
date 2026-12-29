using System.Text.Json.Serialization;

namespace EngineeringIntelligence.AI.Core;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MetadataFilter(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Department = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Environment = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DocumentType = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Technology = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Severity = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Tags = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Service = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Team = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? ErrorCodes = null)
{
    public int CountActiveFilters() => new[] { Department, Environment, Category, DocumentType, Technology, Severity, Service, Team }.Count(x => x is not null)
        + (Tags is { Count: > 0 } ? 1 : 0) + (ErrorCodes is { Count: > 0 } ? 1 : 0);

    internal DocumentMetadata AsMetadata() => new(Department, Environment, Category, DocumentType, Technology, Severity,
        Tags is { Count: > 0 } ? Tags : null, Service, Team, ErrorCodes is { Count: > 0 } ? ErrorCodes : null);

    public bool Matches(DocumentMetadata? metadata)
    {
        metadata ??= new DocumentMetadata();
        return (Department is null || Department == metadata.Department)
            && (Environment is null || Environment == metadata.Environment)
            && (Category is null || Category == metadata.Category)
            && (DocumentType is null || DocumentType == metadata.DocumentType)
            && (Technology is null || Technology == metadata.Technology)
            && (Severity is null || Severity == metadata.Severity)
            && (Service is null || Service == metadata.Service)
            && (Team is null || Team == metadata.Team)
            && (Tags is null || Tags.All(tag => metadata.Tags?.Contains(tag, StringComparer.Ordinal) == true))
            && (ErrorCodes is null || ErrorCodes.All(code => metadata.ErrorCodes?.Contains(code, StringComparer.Ordinal) == true));
    }
}
