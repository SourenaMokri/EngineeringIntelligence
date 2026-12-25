namespace EngineeringIntelligence.AI.Core;

public static class ModelRequestValidator
{
    public static void Validate(ModelRequest request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ModelId);
        if (request.InferenceConfig.MaxTokens is <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "MaxTokens must be positive.");
        if (request.Messages.Count == 0)
            throw new ArgumentException("At least one message is required.", nameof(request));
        foreach (var message in request.Messages)
        {
            if (message.Role is not ("user" or "assistant") || message.Content.Count == 0)
                throw new ArgumentException("Messages require a supported role and content.", nameof(request));
        }
    }
}
