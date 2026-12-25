namespace EngineeringIntelligence.Api.Configuration;

public sealed class ModelPricing
{
    public string ModelId { get; set; } = string.Empty;

    public decimal InputPricePerMillion { get; set; }

    public decimal OutputPricePerMillion { get; set; }

    public int InputReservationTokens { get; set; }
}
