
namespace EngineeringIntelligence.Application;

public interface IEngineeringAnalysisWorkflow
{
    Task<EngineeringAnalysisResponse> ExecuteAsync(
        EngineeringAnalysisRequest request,
        CancellationToken cancellationToken = default);
}
