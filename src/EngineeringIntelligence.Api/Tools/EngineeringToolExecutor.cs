using Amazon.BedrockRuntime.Model;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Api.Services;
using System.Diagnostics;
using System.Text.Json;

namespace EngineeringIntelligence.Api.Tools;

public sealed class EngineeringToolExecutor(
    EngineeringTools tools,
    AiOperationObserver observer,
    ILogger<EngineeringToolExecutor> logger)
{
    public (ToolResultBlock Result, ToolExecution Execution)
        Execute(ToolUseBlock toolUse)
    {
        return ExecuteAsync(toolUse).GetAwaiter().GetResult();
    }

    public async Task<(ToolResultBlock Result, ToolExecution Execution)>
        ExecuteAsync(
            ToolUseBlock toolUse,
            CancellationToken cancellationToken = default,
            bool simulated = true)
    {
        var stopwatch = Stopwatch.StartNew();

        var argument = string.Empty;
        var success = true;

        object result;

        try
        {
            result = await observer.ObserveAsync<object>(
                operationType: "tool",
                operationName: toolUse.Name,
                simulated: simulated,
                operation: ct =>
                {
                    ct.ThrowIfCancellationRequested();

                    var parameterName = toolUse.Name switch
                    {
                        "get_service_status" => "serviceName",

                        "get_recent_deployments" => "serviceName",

                        "get_incident_details" => "incidentId",

                        _ => throw new InvalidOperationException(
                            "Unknown tool.")
                    };

                    if (!toolUse.Input.IsDictionary())
                    {
                        throw new ArgumentException(
                            "Tool input must be an object.");
                    }

                    var input = toolUse.Input.AsDictionary();

                    if (input.Count != 1 ||
                        !input.TryGetValue(parameterName, out var value) ||
                        !value.IsString())
                    {
                        throw new ArgumentException(
                            $"Expected one string argument named {parameterName}.");
                    }

                    argument = value.AsString().Trim();

                    if (string.IsNullOrWhiteSpace(argument) ||
                        argument.Length > 100)
                    {
                        throw new ArgumentException(
                            "Invalid tool argument.");
                    }

                    var toolValue = toolUse.Name switch
                    {
                        "get_service_status" =>
                            tools.GetServiceStatus(argument),

                        "get_recent_deployments" =>
                            tools.GetRecentDeployments(argument),

                        "get_incident_details" =>
                            tools.GetIncidentDetails(argument),

                        _ => throw new InvalidOperationException(
                            "Unknown tool.")
                    };
                    return Task.FromResult(toolValue);
                },
                cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            success = false;

            logger.LogWarning(
                exception,
                "Tool execution failed for {ToolName}",
                toolUse.Name);

            result = new
            {
                Error = "Tool execution failed. Check the tool and its arguments."
            };
        }

        stopwatch.Stop();

        logger.LogInformation(
            "Tool {ToolName} completed. Success: {Success}. Duration: {Duration}ms",
            toolUse.Name,
            success,
            stopwatch.ElapsedMilliseconds);

        var toolResult = new ToolResultBlock
        {
            ToolUseId = toolUse.ToolUseId,
            Content =
            [
                new ToolResultContentBlock
                {
                    Text = JsonSerializer.Serialize(result)
                }
            ]
        };

        var execution = new ToolExecution(
            ToolName: toolUse.Name,
            Argument: argument,
            Success: success,
            DurationMs: stopwatch.ElapsedMilliseconds
        );

        return (toolResult, execution);
    }
}
