using EngineeringIntelligence.Api.Contracts;

namespace EngineeringIntelligence.Api.Services;

public interface IEngineeringAnalysisWorkflow
{
    Task<EngineeringAnalysisResponse> ExecuteAsync(
        EngineeringAnalysisRequest request,
        CancellationToken cancellationToken = default);
}
