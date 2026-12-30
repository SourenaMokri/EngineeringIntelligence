using System.Security;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Infrastructure;

public sealed class FilePromptProvider : IPromptProvider, ISemanticCachePromptProvider
{
    public async Task<(string Prompt, string Version)> GetAsync(CancellationToken token) =>
        (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Prompts", "EngineeringKnowledge", "v1", "system.txt"), token), "engineering-knowledge-v1");
    private readonly string _promptsDirectory;

    public FilePromptProvider()
    {
        _promptsDirectory = Path.Combine(
            AppContext.BaseDirectory,
            "Prompts");
    }

    public async Task<string> GetStructuredMeetingSystemPromptAsync(
        string schema,
        CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "Prompts",
            "MeetingSummary",
            "v3",
            "system.txt");

        var template = await File.ReadAllTextAsync(
            path,
            cancellationToken);

        if (!template.Contains("{{SCHEMA}}"))
        {
            throw new InvalidOperationException(
                "Structured prompt is missing the schema placeholder.");
        }

        return template.Replace(
            "{{SCHEMA}}",
            schema,
            StringComparison.Ordinal);
    }

    public async Task<PromptTemplate>
        GetMeetingSummaryPromptAsync(
            string transcript,
            string version,
            CancellationToken cancellationToken = default)
    {
        if (version is not ("v1" or "v2" or "v3"))
        {
            throw new ArgumentException(
                "Unsupported prompt version.",
                nameof(version));
        }

        var directory = Path.Combine(
            _promptsDirectory,
            "MeetingSummary",
            version);

        var systemPromptPath = Path.Combine(_promptsDirectory, "MeetingSummary", "system.txt");

        var userPromptPath = Path.Combine(
            directory,
            "user.txt");

        var systemPrompt = await File.ReadAllTextAsync(
            systemPromptPath,
            cancellationToken);

        var userTemplate = await File.ReadAllTextAsync(
            userPromptPath,
            cancellationToken);

        if (!userTemplate.Contains(
                "{{transcript}}",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Transcript placeholder is missing.");
        }

        var escapedTranscript =
            SecurityElement.Escape(transcript)
            ?? string.Empty;

        var userPrompt = userTemplate.Replace(
            "{{transcript}}",
            escapedTranscript,
            StringComparison.Ordinal);

        return new PromptTemplate(
            systemPrompt,
            userPrompt,
            version);
    }
}
