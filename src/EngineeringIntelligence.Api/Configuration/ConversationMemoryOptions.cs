namespace EngineeringIntelligence.Api.Configuration;

public sealed class ConversationMemoryOptions
{
    public int MaxHistoryMessages { get; set; } = 10;

    public int MaxHistoryTokens { get; set; } = 2000;

    public int ExpirationMinutes { get; set; } = 30;

    public bool EnableSummarization { get; set; } = false;

    public int MaxSummaryCharacters { get; set; } = 1200;
}
