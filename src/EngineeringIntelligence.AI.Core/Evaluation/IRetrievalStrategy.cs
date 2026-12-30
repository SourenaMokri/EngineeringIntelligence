namespace EngineeringIntelligence.AI.Core;

public interface IRetrievalStrategy
{
    string Name { get; }

    Task<IReadOnlyList<string>> SearchAsync(
        string query,
        int topK,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> SearchAsync(string query, int topK, MetadataFilter? filters,
        CancellationToken cancellationToken)
        => filters is null ? SearchAsync(query, topK, cancellationToken)
            : throw new ArgumentException("This strategy does not support metadata filters.");
}
