namespace EngineeringIntelligence.Application;

public sealed class KeywordSearchOptions
{
    public const string SectionName = "KeywordSearch";
    public int DefaultTopK { get; set; } = 5;
    public int MaxTopK { get; set; } = 100;
    public int MaxQueryLength { get; set; } = 2000;
}

public sealed class KeywordSearchValidationException(string message) : Exception(message);
