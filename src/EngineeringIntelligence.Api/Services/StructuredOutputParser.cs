using System.Text.Json;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace EngineeringIntelligence.Api.Services;

public sealed class StructuredOutputParser
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,

        PropertyNameCaseInsensitive = false,

        UnmappedMemberHandling =
            JsonUnmappedMemberHandling.Disallow,

        RespectRequiredConstructorParameters = true,

        RespectNullableAnnotations = true,

        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    public string GenerateSchema<T>()
    {
        var schema = Options.GetJsonSchemaAsNode(
            typeof(T),
            new JsonSchemaExporterOptions
            {
                TreatNullObliviousAsNonNullable = true
            });

        return schema.ToJsonString();
    }

    public T Parse<T>(string json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new JsonException(
                "The model returned an empty response.");
        }

        return JsonSerializer.Deserialize<T>(json, Options)
            ?? throw new JsonException(
                "The model returned a null response.");
    }
}
