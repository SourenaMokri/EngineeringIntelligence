namespace EngineeringIntelligence.Api.Contracts;

public record EngineeringAnalysisRequest(
    string Transcript,
    AnalysisMode Mode = AnalysisMode.Parallel
);
