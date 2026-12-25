using System.Text.Json;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Api.Services;
using Xunit;

namespace EngineeringIntelligence.Tests;

public sealed class StructuredOutputParserTests
{
    private readonly StructuredOutputParser _parser = new();

    [Fact]
    public void Parse_ValidJson_ReturnsTypedObject()
    {
        var json = """
            {
              "summary": "Deployment discussion",
              "decisions": [],
              "actionItems": [
                {
                  "description": "Investigate timeout",
                  "owner": "David",
                  "dueDate": null
                }
              ],
              "risks": []
            }
            """;

        var result = _parser
            .Parse<StructuredMeetingSummary>(json);

        Assert.Equal("Deployment discussion", result.Summary);
        Assert.Single(result.ActionItems);
        Assert.Equal("David", result.ActionItems[0].Owner);
        Assert.Null(result.ActionItems[0].DueDate);
    }

    [Fact]
    public void Parse_MalformedJson_ThrowsException()
    {
        var json = """
            {
              "summary": "Incomplete JSON"
            """;

        Assert.Throws<JsonException>(() =>
            _parser.Parse<StructuredMeetingSummary>(json));
    }

    [Fact]
    public void Parse_MissingProperties_ThrowsException()
    {
        var json = """
            {
              "summary": "Meeting completed"
            }
            """;

        Assert.Throws<JsonException>(() =>
            _parser.Parse<StructuredMeetingSummary>(json));
    }

    [Fact]
    public void Parse_UnknownProperty_ThrowsException()
    {
        var json = """
            {
              "summary": "Meeting completed",
              "decisions": [],
              "actionItems": [],
              "risks": [],
              "unexpected": true
            }
            """;

        Assert.Throws<JsonException>(() =>
            _parser.Parse<StructuredMeetingSummary>(json));
    }

    [Fact]
    public void Parse_InvalidDataType_ThrowsException()
    {
        var json = """
            {
              "summary": "Meeting completed",
              "decisions": [],
              "actionItems": "David",
              "risks": []
            }
            """;

        Assert.Throws<JsonException>(() =>
            _parser.Parse<StructuredMeetingSummary>(json));
    }
}
