namespace EngineeringIntelligence.AI.Core;

public static class ModelRequests
{
    public static ModelRequest Text(string modelId, string? systemPrompt, string userPrompt,
        int maxTokens = 512, float temperature = 0.2f) => new()
        {
            ModelId = modelId,
            System = string.IsNullOrWhiteSpace(systemPrompt) ? null : [new ModelSystemMessage { Text = systemPrompt }],
            Messages = [new ModelMessage { Content = [new ModelContent { Text = userPrompt }] }],
            InferenceConfig = new ModelInferenceOptions { MaxTokens = maxTokens, Temperature = temperature }
        };
}
