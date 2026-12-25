namespace EngineeringIntelligence.Api.Contracts;

public sealed class RoutedChatRequest
{
    public string Message { get; set; } = string.Empty;

    public RoutingStrategy Strategy { get; set; }
        = RoutingStrategy.Balanced;

    public bool RequiresTools { get; set; }

    public bool RequiresImages { get; set; }

    public bool RequiresStreaming { get; set; }

    public bool AllowFallback { get; set; } = true;
}
