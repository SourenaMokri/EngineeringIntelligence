namespace EngineeringIntelligence.Application;

public sealed record CompareEmbeddingsResponse(
    double CosineSimilarity,
    double CosineDistance,
    int Dimensions);
