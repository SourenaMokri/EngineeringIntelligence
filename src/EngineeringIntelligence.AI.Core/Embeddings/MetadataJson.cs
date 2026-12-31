using System.Text.Json;
using System.Text.Json.Serialization;

namespace EngineeringIntelligence.AI.Core;

public static class MetadataJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string Serialize(DocumentMetadata? metadata)
    {
        Validate(metadata);
        return JsonSerializer.Serialize(metadata ?? new DocumentMetadata(), Options);
    }

    public static string SerializeFilters(MetadataFilter? filters) => Serialize(filters?.AsMetadata());
    public static DocumentMetadata? Deserialize(string? json)
    {
        if (json is null) return null;
        // JSON null is absent metadata; other non-object values (including double-serialized
        // objects) remain data errors. Do not hide malformed stored metadata.
        return JsonSerializer.Deserialize<DocumentMetadata>(json, Options);
    }

    public static void Validate(DocumentMetadata? metadata)
    {
        if (metadata is null) return;
        var fields = new[] { metadata.Department, metadata.Environment, metadata.Category, metadata.DocumentType, metadata.Technology, metadata.Severity, metadata.Service, metadata.Team };
        if (fields.Any(value => value is not null && (string.IsNullOrWhiteSpace(value) || value.Length > 100))
            || metadata.Tags is { Count: > 20 }
            || metadata.Tags?.Any(value => string.IsNullOrWhiteSpace(value) || value.Length > 100) == true
            || metadata.ErrorCodes is { Count: > 20 }
            || metadata.ErrorCodes?.Any(value => string.IsNullOrWhiteSpace(value) || DocumentIdentifiers.ExactCode(value) != value) == true
            || metadata.Source is not null && (string.IsNullOrWhiteSpace(metadata.Source) || metadata.Source.Length > 1000))
            throw new InvalidMetadataException();
    }

    public static void ValidateFilters(MetadataFilter? filters) => Validate(filters?.AsMetadata());
}
