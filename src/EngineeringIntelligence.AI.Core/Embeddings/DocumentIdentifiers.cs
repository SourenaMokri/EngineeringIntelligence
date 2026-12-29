using System.Text.RegularExpressions;

namespace EngineeringIntelligence.AI.Core;

public static partial class DocumentIdentifiers
{
    [GeneratedRegex(@"(?<![A-Za-z0-9_-])(?:E-[A-Z][A-Z0-9]{1,15}-[0-9]{3,6}|HTTP[ \t]+[1-5][0-9]{2})(?![A-Za-z0-9_-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RecognizedCode();

    public static string? ExactCode(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var text = query.Trim();
        var match = RecognizedCode().Match(text);
        return match.Success && match.Index == 0 && match.Length == text.Length ? Normalize(match.Value) : null;
    }

    private static string Normalize(string value) => value.StartsWith("HTTP", StringComparison.OrdinalIgnoreCase)
        ? "HTTP " + value[^3..] : value.ToUpperInvariant();

    public static DocumentMetadata Enrich(DocumentMetadata? metadata, string text)
    {
        metadata ??= new DocumentMetadata();
        var codes = (metadata.ErrorCodes ?? []).Concat(RecognizedCode().Matches(text).Select(match => Normalize(match.Value)))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (codes.Length > 20) throw new InvalidMetadataException();
        return metadata with { ErrorCodes = codes.Length > 0 ? codes : null };
    }
}
