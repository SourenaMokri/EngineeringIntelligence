using System.ComponentModel.DataAnnotations;

namespace EngineeringIntelligence.Api.Contracts;

public sealed record EmbeddingRequest(
    [Required]
    [MaxLength(50_000)]
    string Text);
