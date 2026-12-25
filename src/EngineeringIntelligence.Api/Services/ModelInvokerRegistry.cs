using Amazon.BedrockRuntime;
using EngineeringIntelligence.Api.Configuration;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Services;

public sealed class ModelInvokerRegistry
{
    private readonly Dictionary<
        string,
        IResilientBedrockInvoker> _invokers;

    public ModelInvokerRegistry(
        ModelCatalog catalog,
        IAmazonBedrockRuntime bedrock,
        IOptions<AiResilienceOptions> options,
        MeteredBedrockExecutor meteredExecutor,
        AiConcurrencyLimiter concurrencyLimiter,
        ILoggerFactory loggerFactory)
    {
        _invokers = new Dictionary<
            string,
            IResilientBedrockInvoker>(
                StringComparer.OrdinalIgnoreCase);

        foreach (var model in catalog.GetAll())
        {
            var pipeline = new AiResiliencePipeline(
                options,
                loggerFactory.CreateLogger<AiResiliencePipeline>());

            var invoker = new ResilientBedrockInvoker(
                bedrock,
                pipeline,
                meteredExecutor,
                concurrencyLimiter,
                options,
                loggerFactory.CreateLogger<ResilientBedrockInvoker>());

            _invokers.Add(model.Name, invoker);
        }
    }

    public IResilientBedrockInvoker Get(string modelName)
    {
        if (!_invokers.TryGetValue(modelName, out var invoker))
        {
            throw new InvalidOperationException(
                $"No invoker registered for {modelName}.");
        }

        return invoker;
    }
}
