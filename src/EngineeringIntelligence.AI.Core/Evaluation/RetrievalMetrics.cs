namespace EngineeringIntelligence.AI.Core;

public sealed record RetrievalMetrics(
    double Precision,
    double Recall,
    double Hit,
    double ReciprocalRank,
    double Ndcg);
