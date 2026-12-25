using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Contracts;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Services;

public sealed class ConversationService
    : IConversationService
{
    private readonly IConversationStore _store;
    private readonly IConversationContextBuilder _contextBuilder;
    private readonly IBedrockChatService _bedrockChatService;
    private readonly IConversationSummarizer _summarizer;
    private readonly ConversationMemoryOptions _options;
    private readonly ILogger<ConversationService> _logger;

    public ConversationService(
        IConversationStore store,
        IConversationContextBuilder contextBuilder,
        IBedrockChatService bedrockChatService,
        IConversationSummarizer summarizer,
        IOptions<ConversationMemoryOptions> options,
        ILogger<ConversationService> logger)
    {
        _store = store;
        _contextBuilder = contextBuilder;
        _bedrockChatService = bedrockChatService;
        _summarizer = summarizer;
        _options = options.Value;
        _logger = logger;
    }

    public CreateConversationResponse Create()
    {
        var conversation = _store.Create();

        return new CreateConversationResponse(
            conversation.Id,
            conversation.CreatedAt);
    }

    public async Task<ConversationChatResponse?>
        SendMessageAsync(
            Guid conversationId,
            string message,
            CancellationToken cancellationToken = default)
    {
        var conversation = _store.Get(conversationId);

        if (conversation is null)
        {
            return null;
        }

        await conversation.Gate.WaitAsync(
            cancellationToken);

        try
        {
            var context = await BuildContextAsync(
                conversation,
                cancellationToken);

            _logger.LogInformation(
                """
                Processing conversation {ConversationId}.
                Stored messages: {TotalMessages}.
                History messages used: {HistoryMessages}.
                Estimated history tokens: {HistoryTokens}.
                """,
                conversationId,
                conversation.Messages.Count,
                context.Messages.Count,
                context.EstimatedTokens);

            var requestedAt = DateTimeOffset.UtcNow;

            var response =
                await _bedrockChatService.ChatWithToolsAsync(
                    message,
                    context.Messages,
                    context.Summary,
                    cancellationToken);

            conversation.Messages.Add(
                new ConversationMessage(
                    "user",
                    message,
                    requestedAt));

            conversation.Messages.Add(
                new ConversationMessage(
                    "assistant",
                    response.Answer,
                    DateTimeOffset.UtcNow));

            conversation.LastUpdatedAt =
                DateTimeOffset.UtcNow;

            return new ConversationChatResponse(
                conversation.Id,
                response.Answer,
                response.ModelId,
                response.ModelCalls,
                response.InputTokens,
                response.OutputTokens,
                response.DurationMs,
                conversation.Messages.Count,
                context.Messages.Count,
                context.EstimatedTokens,
                !string.IsNullOrWhiteSpace(context.Summary),
                response.ToolExecutions);
        }
        finally
        {
            conversation.Gate.Release();
        }
    }

    private async Task<ConversationContext> BuildContextAsync(
        Conversation conversation,
        CancellationToken cancellationToken)
    {
        var context = _contextBuilder.Build(conversation);

        if (!_options.EnableSummarization)
        {
            return context;
        }

        while (context.ExcludedMessageCount >
               conversation.SummarizedMessageCount)
        {
            var pendingMessageCount =
                context.ExcludedMessageCount
                - conversation.SummarizedMessageCount;

            var messagesToSummarize = conversation.Messages
                .Skip(conversation.SummarizedMessageCount)
                .Take(Math.Min(pendingMessageCount, 10))
                .ToArray();

            try
            {
                var summary = await _summarizer.SummarizeAsync(
                    conversation.Summary,
                    messagesToSummarize,
                    cancellationToken);

                conversation.Summary = summary;

                conversation.SummarizedMessageCount +=
                    messagesToSummarize.Length;

                _logger.LogInformation(
                    """
                    Conversation {ConversationId} summarised.
                    Summarised messages: {MessageCount}.
                    Summary characters: {SummaryLength}.
                    """,
                    conversation.Id,
                    conversation.SummarizedMessageCount,
                    summary.Length);

                context = _contextBuilder.Build(conversation);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Could not summarise conversation {ConversationId}.",
                    conversation.Id);

                break;
            }
        }

        return context;
    }

    public async Task<ConversationHistoryResponse?>
        GetHistoryAsync(
            Guid conversationId,
            CancellationToken cancellationToken = default)
    {
        var conversation = _store.Get(conversationId);

        if (conversation is null)
        {
            return null;
        }

        await conversation.Gate.WaitAsync(
            cancellationToken);

        try
        {
            return new ConversationHistoryResponse(
                conversation.Id,
                conversation.CreatedAt,
                conversation.LastUpdatedAt,
                conversation.Summary,
                conversation.Messages.Count,
                conversation.Messages.ToArray());
        }
        finally
        {
            conversation.Gate.Release();
        }
    }

    public void Delete(Guid conversationId)
    {
        _store.Delete(conversationId);
    }
}
