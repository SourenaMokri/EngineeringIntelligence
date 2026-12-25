namespace EngineeringIntelligence.Application;

public record EngineeringAnalysisResponse(
    Guid WorkflowId,
    AnalysisMode Mode,
    string Report,
    int ModelCalls,
    long TotalDurationMs,
    IReadOnlyList<AnalysisStageResult> Stages
);
