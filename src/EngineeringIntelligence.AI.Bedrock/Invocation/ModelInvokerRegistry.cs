using Amazon.BedrockRuntime;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.AI.Bedrock;

public sealed class ModelInvokerRegistry : IModelInvokerRegistry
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
        ILoggerFactory loggerFactory,
        StreamingModelExecutor streamingExecutor)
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
            _modelInvokers.Add(model.Name, new BedrockModelInvoker(invoker, bedrock, streamingExecutor));
        }
    }

    private readonly Dictionary<string, IModelInvoker> _modelInvokers = new(StringComparer.OrdinalIgnoreCase);

    public IModelInvoker GetInvoker(string modelName) => _modelInvokers.TryGetValue(modelName, out var invoker)
        ? invoker : throw new InvalidOperationException($"No invoker registered for {modelName}.");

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
