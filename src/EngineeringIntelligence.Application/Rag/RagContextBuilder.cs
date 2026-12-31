using System.Diagnostics;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class RagContextBuilder(ITokenEstimator tokens, IOptions<RagOptions> options) : IRagContextBuilder
{
    public RagContext Build(IReadOnlyList<RagEvidence> evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        using var activity = AiTelemetry.ActivitySource.StartActivity("rag.context.build");
        var settings = options.Value;
        // Reserve output and instruction space, plus the worst-case JSON-escaped question.
        var questionTokens = tokens.Estimate(new string('x', settings.MaxQuestionLength * 6 + 2));
        var budget = Math.Min(settings.MaxContextTokens,
            settings.ModelContextWindowTokens - settings.MaxOutputTokens - settings.PromptReserveTokens - questionTokens);
        var sources = new List<RagEvidence>();
        var seen = new HashSet<(string DocumentId, string ChunkId)>();
        var context = "";
        foreach (var item in evidence)
        {
            if (string.IsNullOrWhiteSpace(item.DocumentId) || string.IsNullOrWhiteSpace(item.ChunkId)
                || string.IsNullOrWhiteSpace(item.Content) || seen.Contains((item.DocumentId, item.ChunkId)))
                continue;

            // JSON encoding keeps source content distinguishable from our block boundaries.
            var block = $"[Source {sources.Count + 1}]\n" + JsonSerializer.Serialize(new
            {
                documentId = item.DocumentId,
                chunkId = item.ChunkId,
                title = item.Title,
                sourceUri = item.SourceUri,
                documentVersion = item.DocumentVersion,
                metadata = item.Metadata,
                content = item.Content
            });
            var candidate = context.Length == 0 ? block : context + "\n\n" + block;
            if (tokens.Estimate(candidate) > budget) continue;
            context = candidate;
            sources.Add(item);
            seen.Add((item.DocumentId, item.ChunkId));
        }

        var count = tokens.Estimate(context);
        activity?.SetTag("rag.evidence.included", sources.Count);
        activity?.SetTag("rag.context.tokens", count);
        activity?.SetTag("rag.context.budget", budget);
        activity?.SetStatus(ActivityStatusCode.Ok);
        return new RagContext
        {
            Evidence = sources.ToArray(),
            FormattedContext = context,
            TokenCount = count
        };
    }
}
