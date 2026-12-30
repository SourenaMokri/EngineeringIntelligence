using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace EngineeringIntelligence.Tests;

public sealed class MetadataTests
{
    [Fact]
    public void DevelopmentTenant_SnapshotsOneTrustedTenantForParallelBranches()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Lab:TenantId"] = "tenant-a" }).Build();
        var context = new DevelopmentTenantContext(config, new TestEnvironment());
        Assert.Equal("tenant-a", context.TenantId);
        config["Lab:TenantId"] = "tenant-b";
        Assert.Equal("tenant-a", context.TenantId);
        Assert.Equal("tenant-b", new DevelopmentTenantContext(config, new TestEnvironment()).TenantId);
    }

    [Fact]
    public void Serialization_OmitsNullsUsesCamelCaseAndTreatsEmptyFiltersAsUnrestricted()
    {
        Assert.Equal("{}", MetadataJson.Serialize(null));
        Assert.Equal("{}", MetadataJson.SerializeFilters(new MetadataFilter(Tags: [])));
        Assert.Equal("{\"department\":\"Engineering\",\"documentType\":\"runbook\"}",
            MetadataJson.Serialize(new DocumentMetadata(Department: "Engineering", DocumentType: "runbook")));
        Assert.Equal(new DocumentMetadata(), MetadataJson.Deserialize("{}"));
        Assert.True(new MetadataFilter(Tags: []).Matches(new DocumentMetadata()));
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("")]
    public void Validation_RejectsBlankValuesAndTags(string value)
    {
        Assert.Throws<InvalidMetadataException>(() => MetadataJson.ValidateFilters(new MetadataFilter(Department: value)));
        Assert.Throws<InvalidMetadataException>(() => MetadataJson.Validate(new DocumentMetadata(Tags: [value])));
    }

    [Fact]
    public void Validation_RejectsOversizedFieldsAndExcessiveTags()
    {
        Assert.Throws<InvalidMetadataException>(() => MetadataJson.Validate(new DocumentMetadata(Technology: new string('x', 101))));
        Assert.Throws<InvalidMetadataException>(() => MetadataJson.ValidateFilters(new MetadataFilter(Tags: Enumerable.Repeat("tag", 21).ToArray())));
    }

    [Fact]
    public void OldRequests_DeserializeWithNoMetadataOrFilters()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.Null(JsonSerializer.Deserialize<IndexDocumentRequest>("""{"id":"id","title":"title","content":"content"}""", options)!.Metadata);
        var request = JsonSerializer.Deserialize<SemanticSearchRequest>("""{"query":"query"}""", options)!;
        Assert.Null(request.Filters);
        Assert.Equal(3, request.TopK);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<MetadataFilter>("""{"unsupported":"value"}""", options));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void DevelopmentTenant_RefusesLabTenantOutsideDevelopment(string environment)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Lab:TenantId"] = "tenant-a" }).Build();
        var context = new DevelopmentTenantContext(config, new TestEnvironment { EnvironmentName = environment });
        Assert.Throws<InvalidOperationException>(() => context.TenantId);
    }

    [Fact]
    public void DevelopmentTenant_RequiresExplicitConfiguredTenant()
    {
        var config = new ConfigurationBuilder().Build();
        Assert.Throws<InvalidOperationException>(() => new DevelopmentTenantContext(config, new TestEnvironment()).TenantId);
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
