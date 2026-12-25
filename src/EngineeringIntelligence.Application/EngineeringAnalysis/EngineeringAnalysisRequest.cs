namespace EngineeringIntelligence.Application;

public record EngineeringAnalysisRequest(
    string Transcript,
    AnalysisMode Mode = AnalysisMode.Parallel
);
