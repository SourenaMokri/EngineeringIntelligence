namespace EngineeringIntelligence.Api.Contracts;

public sealed class Conversation
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public DateTimeOffset CreatedAt { get; init; }
        = DateTimeOffset.UtcNow;

    public DateTimeOffset LastUpdatedAt { get; set; }
        = DateTimeOffset.UtcNow;

    public List<ConversationMessage> Messages { get; } = [];

    public string? Summary { get; set; }

    public int SummarizedMessageCount { get; set; }

    public SemaphoreSlim Gate { get; } = new(1, 1);
}
