namespace EngineeringIntelligence.Api.Contracts;

public record AnalysisStageResult(
    string Stage,
    string Output,
    long DurationMs
);
