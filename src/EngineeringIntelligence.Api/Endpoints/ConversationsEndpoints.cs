using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Endpoints;

public static class ConversationsEndpoints
{
    public static void MapConversationsEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/ai/conversations");
        group.MapPost(
            "",
            (IConversationService service) =>
            {
                var conversation = service.Create();

                return Results.Created(
                    $"/api/ai/conversations/{conversation.ConversationId}",
                    conversation);
            });

        group.MapPost(
            "/{conversationId:guid}/messages",
            async (
                Guid conversationId,
                ConversationChatRequest request,
                IConversationService service,
                CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(request.Message))
                {
                    return Results.BadRequest(new
                    {
                        error = "Message is required."
                    });
                }

                if (request.Message.Length > 10000)
                {
                    return Results.BadRequest(new
                    {
                        error = "Message exceeds 10,000 characters."
                    });
                }

                var response = await service.SendMessageAsync(
                    conversationId,
                    request.Message,
                    cancellationToken);

                return response is null
                    ? Results.NotFound(new
                    {
                        error = "Conversation not found or expired."
                    })
                    : Results.Ok(response);
            })
            .RequireRateLimiting("ai-api");

        group.MapGet(
            "/{conversationId:guid}",
            async (
                Guid conversationId,
                IConversationService service,
                CancellationToken cancellationToken) =>
            {
                var history = await service.GetHistoryAsync(
                    conversationId,
                    cancellationToken);

                return history is null
                    ? Results.NotFound(new
                    {
                        error = "Conversation not found or expired."
                    })
                    : Results.Ok(history);
            });

        group.MapDelete(
            "/{conversationId:guid}",
            (
                Guid conversationId,
                IConversationService service) =>
            {
                service.Delete(conversationId);

                return Results.NoContent();
            });

    }
}
