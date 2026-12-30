namespace EngineeringIntelligence.AI.Core;

public sealed record SearchCandidate(string ChunkId, string DocumentId, string Content, double Score)
{
    public string Title { get; init; } = "";
    public DocumentMetadata? Metadata { get; init; }
}

public static class CandidateRetrievalLimits
{
    public const int Maximum = 100;
    public static void Validate(int candidateK)
    {
        if (candidateK < 1 || candidateK > Maximum) throw new ArgumentOutOfRangeException(nameof(candidateK));
    }
}

public interface ISemanticRetriever
{
    Task<IReadOnlyList<SearchCandidate>> RetrieveAsync(string query, int candidateK, MetadataFilter? filters, CancellationToken cancellationToken);
}

public sealed class RetrievalUnavailableException(string message, Exception? innerException = null) : Exception(message, innerException);
