using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Tests;

public sealed class RagContractTests
{
    [Fact]
    public void Requests_DefaultToFiveResultsWithoutFiltersOrReranking()
    {
        var request = new RagRequest("How is a deployment rolled back?");
        var retrieval = new RagRetrievalRequest(request.Question);

        Assert.Equal(request.Question, retrieval.Query);
        Assert.Equal(5, request.TopK);
        Assert.Equal(5, retrieval.TopK);
        Assert.Null(request.Filters);
        Assert.Null(retrieval.Filters);
        Assert.False(request.UseReranking);
        Assert.False(retrieval.UseReranking);
    }

    [Fact]
    public void ContextAndPrompt_AllowEmptyEvidence()
    {
        var context = new RagContext();
        var template = new PromptTemplate("system", "question", "v1");
        var prompt = new RagPrompt(template);

        Assert.Empty(context.Content);
        Assert.Empty(context.Evidence);
        Assert.Empty(prompt.Evidence);
        Assert.Same(template, prompt.Template);
    }

    [Fact]
    public void Evidence_PreservesDistinctChunkIdentityAndSourceMetadata()
    {
        var metadata = new DocumentMetadata(Department: "Engineering", Tags: ["runbook"],
            Source: "https://knowledge.example/runbooks/rollback");
        var first = new RagEvidence("runbooks/rollback", "runbooks/rollback:0", "Rollback", "Step one", 0.8,
            Metadata: metadata);
        var second = first with { ChunkId = "runbooks/rollback:1", Content = "Step two" };
        var context = new RagContext { Evidence = [first, second] };
        var prompt = new RagPrompt(new PromptTemplate("system", "question", "v1"))
        {
            Evidence = context.Evidence
        };
        var response = new RagResponse("Follow the runbook")
        {
            Sources = prompt.Evidence.Select(e => new RagSource(e.DocumentId, e.ChunkId, e.Title, e.Metadata)).ToArray()
        };

        Assert.Equal(new[] { first.ChunkId, second.ChunkId }, prompt.Evidence.Select(e => e.ChunkId));
        Assert.Equal(new[] { first.ChunkId, second.ChunkId }, response.Sources.Select(s => s.ChunkId));
        Assert.All(prompt.Evidence, evidence =>
        {
            Assert.Equal("runbooks/rollback", evidence.DocumentId);
            Assert.Equal("Rollback", evidence.Title);
            Assert.Same(metadata, evidence.Metadata);
        });
        Assert.All(response.Sources, source =>
        {
            Assert.Equal(first.DocumentId, source.DocumentId);
            Assert.Equal(first.Title, source.Title);
            Assert.Same(metadata, source.Metadata);
            Assert.Equal(metadata.Source, source.Metadata!.Source);
        });
    }

    [Fact]
    public void Response_AllowsEmptySources()
    {
        var response = new RagResponse("There is insufficient evidence to answer.");

        Assert.Empty(response.Sources);
    }

    [Fact]
    public void Evidence_KeepsRetrievalAndRerankingScoresSeparate()
    {
        var retrieved = new RagEvidence("document", "chunk", "Title", "Content", 0.032);
        var reranked = retrieved with { RerankScore = 0.95 };

        Assert.Null(retrieved.RerankScore);
        Assert.Equal(0.032, reranked.RetrievalScore);
        Assert.Equal(0.95, reranked.RerankScore);
        Assert.Equal(retrieved.DocumentId, reranked.DocumentId);
        Assert.Equal(retrieved.ChunkId, reranked.ChunkId);
    }

    [Fact]
    public void Ingestion_ReusesExistingDocumentContract()
    {
        var document = new IndexDocumentRequest("runbooks/rollback", "Rollback", "Runbook content",
            new DocumentMetadata(Source: "engineering-wiki"));
        var request = new RagIngestionRequest(document);

        Assert.Same(document, request.Document);
    }
}
