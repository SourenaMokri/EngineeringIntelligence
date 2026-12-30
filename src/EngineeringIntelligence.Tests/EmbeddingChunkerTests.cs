using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Tests;

public sealed class EmbeddingChunkerTests
{
    [Fact]
    public void WholeDocumentPreservesLegacyIdentifierAndExactEmbeddingInput()
    {
        var source = new IndexDocumentSource("doc-001", "Title", "Content", "tenant-a", 1);
        var profile = new EmbeddingProfile(Guid.NewGuid(), "v1", "model", 1024, true);
        var chunk = Assert.Single(new EmbeddingChunker().Split(source, profile));
        Assert.Equal("doc-001", chunk.Id);
        Assert.Equal("Title\nContent", chunk.Content);
    }

    [Fact]
    public void FixedChunksHaveStableIdentifiersAndOverlapAndPreserveUnicode()
    {
        var source = new IndexDocumentSource("doc-001", "T", "abcdefghij", "tenant-a", 1);
        var profile = new EmbeddingProfile(Guid.NewGuid(), "v2", "model", 256, true)
        { ChunkingStrategy = "FixedCharacters", ChunkSize = 6, ChunkOverlap = 2 };
        var chunker = new EmbeddingChunker();
        var chunks = chunker.Split(source, profile);
        Assert.Equal(new[] { "T\nabcd", "cdefgh", "ghij" }, chunks.Select(c => c.Content));
        Assert.Equal(chunks, chunker.Split(source, profile));
        var unicode = chunker.Split(source with { Content = "abc😀def😀gh" }, profile);
        Assert.All(unicode, c => Assert.DoesNotContain('\uFFFD', System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(c.Content))));
        Assert.All(chunks, c => Assert.Equal(source.Id, c.DocumentId));
    }
}
