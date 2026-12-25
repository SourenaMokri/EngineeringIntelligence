using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class EngineeringAnalysisWorkflow(
    IChatService chatService)
    : IEngineeringAnalysisWorkflow
{
    public async Task<EngineeringAnalysisResponse> ExecuteAsync(
        EngineeringAnalysisRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Transcript);
        var workflowId = Guid.NewGuid();

        var stopwatch =
            System.Diagnostics.Stopwatch.StartNew();

        IReadOnlyList<AnalysisStageResult> stages =
            request.Mode switch
            {
                AnalysisMode.Single =>
                    await ExecuteSingleAsync(
                        request.Transcript,
                        cancellationToken),

                AnalysisMode.Chained =>
                    await ExecuteChainedAsync(
                        request.Transcript,
                        cancellationToken),

                AnalysisMode.Parallel =>
                    await ExecuteParallelAsync(
                        request.Transcript,
                        cancellationToken),

                _ => throw new ArgumentOutOfRangeException(
                    nameof(request.Mode))
            };

        stopwatch.Stop();

        return new EngineeringAnalysisResponse(
            workflowId,
            request.Mode,
            stages[^1].Output,
            stages.Count,
            stopwatch.ElapsedMilliseconds,
            stages
        );
    }

    private async Task<AnalysisStageResult> RunStageAsync(
        string stage,
        string systemPrompt,
        string input,
        CancellationToken cancellationToken)
    {
        var stopwatch =
            System.Diagnostics.Stopwatch.StartNew();

        var result = await chatService.ChatAsync(
            systemPrompt,
            input,
            cancellationToken);

        stopwatch.Stop();

        if (string.IsNullOrWhiteSpace(result.Response))
        {
            throw new InvalidOperationException(
                $"Stage '{stage}' returned an empty response.");
        }

        return new AnalysisStageResult(
            stage,
            result.Response,
            stopwatch.ElapsedMilliseconds
        );
    }

    private async Task<IReadOnlyList<AnalysisStageResult>>
        ExecuteSingleAsync(
            string transcript,
            CancellationToken cancellationToken)
    {
        var report = await RunStageAsync(
            "GenerateReport",
            EngineeringAnalysisPrompts.GenerateReport,
            transcript,
            cancellationToken);

        return [report];
    }

    private async Task<IReadOnlyList<AnalysisStageResult>>
        ExecuteChainedAsync(
            string transcript,
            CancellationToken cancellationToken)
    {
        var facts = await RunStageAsync(
            "ExtractFacts",
            EngineeringAnalysisPrompts.ExtractFacts,
            transcript,
            cancellationToken);

        var report = await RunStageAsync(
            "GenerateReport",
            EngineeringAnalysisPrompts.GenerateReport,
            facts.Output,
            cancellationToken);

        return [facts, report];
    }

    private async Task<IReadOnlyList<AnalysisStageResult>>
        ExecuteParallelAsync(
            string transcript,
            CancellationToken cancellationToken)
    {
        var facts = await RunStageAsync(
            "ExtractFacts",
            EngineeringAnalysisPrompts.ExtractFacts,
            transcript,
            cancellationToken);

        var risksTask = RunStageAsync(
            "AnalyseRisks",
            EngineeringAnalysisPrompts.AnalyseRisks,
            facts.Output,
            cancellationToken);

        var actionsTask = RunStageAsync(
            "ExtractActions",
            EngineeringAnalysisPrompts.ExtractActions,
            facts.Output,
            cancellationToken);

        var results = await Task.WhenAll(
            risksTask,
            actionsTask);

        var risks = results[0];
        var actions = results[1];

        var combinedInput = $"""
            MEETING FACTS:
            {facts.Output}

            RISK ANALYSIS:
            {risks.Output}

            ACTION ITEMS:
            {actions.Output}
            """;

        var report = await RunStageAsync(
            "GenerateReport",
            EngineeringAnalysisPrompts.GenerateReport,
            combinedInput,
            cancellationToken);

        return [facts, risks, actions, report];
    }
}
