using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class EmbeddingChunker
{
    public IReadOnlyList<EmbeddingChunk> Split(IndexDocumentSource document, EmbeddingProfile profile)
    {
        if (profile.PreprocessingVersion != "TitleContentV1") throw new ArgumentException("Unsupported preprocessing version.");
        var input = document.Title + "\n" + document.Content;
        if (profile.ChunkingStrategy == "WholeDocument")
        {
            if (input.Length > profile.ChunkSize) throw new ArgumentException("Document exceeds whole-document input limit.");
            return [new(document.Id, document.Id, input)];
        }
        if (profile.ChunkingStrategy != "FixedCharacters" || profile.ChunkSize is < 1 or > 50000
            || profile.ChunkOverlap < 0 || profile.ChunkOverlap >= profile.ChunkSize)
            throw new ArgumentException("Invalid chunking configuration.");
        var chunks = new List<EmbeddingChunk>();
        for (var start = 0; start < input.Length;)
        {
            var end = Math.Min(start + profile.ChunkSize, input.Length);
            // Keep UTF-16 surrogate pairs intact before UTF-8 hashing and provider serialization.
            if (end < input.Length && char.IsHighSurrogate(input[end - 1])) end--;
            if (end <= start) throw new ArgumentException("Chunk size cannot represent a Unicode character.");
            chunks.Add(new($"{document.Id.Length}:{document.Id}:{chunks.Count:D6}", document.Id, input[start..end]));
            if (end == input.Length) break;
            var next = Math.Max(start + 1, end - profile.ChunkOverlap);
            if (next < input.Length && char.IsLowSurrogate(input[next])) next++;
            start = next;
        }
        return chunks;
    }
}
