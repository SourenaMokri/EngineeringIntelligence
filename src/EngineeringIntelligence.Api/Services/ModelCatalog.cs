using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Contracts;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Services;

public sealed class ModelCatalog
{
    private readonly IReadOnlyList<ModelDefinition> _models;

    public ModelCatalog(
        IOptions<ModelRoutingOptions> options)
    {
        _models = options.Value.Models
            .Where(x => x.Enabled)
            .ToList();
    }

    public IReadOnlyList<ModelDefinition> GetAll()
    {
        return _models;
    }

    public IReadOnlyList<ModelDefinition> GetEligibleModels(
        RoutedChatRequest request)
    {
        return _models
            .Where(x =>
                !request.RequiresTools ||
                x.SupportsTools)
            .Where(x =>
                !request.RequiresImages ||
                x.SupportsImages)
            .Where(x =>
                !request.RequiresStreaming ||
                x.SupportsStreaming)
            .ToList();
    }
}
