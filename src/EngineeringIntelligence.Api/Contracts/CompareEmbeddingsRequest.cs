using System.ComponentModel.DataAnnotations;

namespace EngineeringIntelligence.Api.Contracts;

public sealed record CompareEmbeddingsRequest(
    [Required, MaxLength(5000)] string Text1,
    [Required, MaxLength(5000)] string Text2);
