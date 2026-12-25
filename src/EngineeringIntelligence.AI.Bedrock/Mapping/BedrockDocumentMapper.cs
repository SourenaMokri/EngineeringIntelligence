using System.Text.Json;
using Amazon.Runtime.Documents;

namespace EngineeringIntelligence.AI.Bedrock;

internal static class BedrockDocumentMapper
{
    internal static Document ToDocument(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => new Document(value.EnumerateObject()
            .ToDictionary(x => x.Name, x => ToDocument(x.Value))),
        JsonValueKind.Array => new Document(value.EnumerateArray().Select(ToDocument).ToArray()),
        JsonValueKind.String => new Document(value.GetString()),
        JsonValueKind.Number when value.TryGetInt64(out var number) => new Document(number),
        JsonValueKind.Number => new Document(value.GetDouble()),
        JsonValueKind.True => new Document(true),
        JsonValueKind.False => new Document(false),
        JsonValueKind.Null => new Document(),
        _ => throw new ArgumentException("Unsupported tool JSON value.", nameof(value))
    };

    internal static JsonElement ToJson(Document value) => JsonSerializer.SerializeToElement(ToObject(value));

    private static object? ToObject(Document value)
    {
        if (value.IsNull()) return null;
        if (value.IsDictionary()) return value.AsDictionary().ToDictionary(x => x.Key, x => ToObject(x.Value));
        if (value.IsList()) return value.AsList().Select(ToObject).ToArray();
        if (value.IsString()) return value.AsString();
        if (value.IsBool()) return value.AsBool();
        if (value.IsInt()) return value.AsInt();
        if (value.IsLong()) return value.AsLong();
        if (value.IsDouble()) return value.AsDouble();
        throw new InvalidOperationException("Unsupported Bedrock tool document.");
    }
}
