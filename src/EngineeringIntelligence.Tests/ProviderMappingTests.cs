using System.Text.Json;
using Amazon.BedrockRuntime;
using Amazon.BedrockRuntime.Model;
using Amazon.Runtime.Documents;
using EngineeringIntelligence.AI.Bedrock;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Tests;

public sealed class ProviderMappingTests
{
    [Fact]
    public void ToRequest_PreservesHistoryToolOrderingIdsAndSchemas()
    {
        var input = JsonSerializer.SerializeToElement(new { serviceName = "payment-service" });
        var request = ModelRequests.Text("nova", "system", "current");
        request = request with
        {
            Tools = EngineeringToolDefinitions.Create(),
            Messages =
            [
                new ModelMessage { Content = [new ModelContent { Text = "question" }] },
                new ModelMessage { Role = "assistant", Content = [new ModelContent
                {
                    ToolUse = new ModelToolCall("use-1", "get_service_status", input)
                }] },
                new ModelMessage { Content = [new ModelContent
                {
                    ToolResult = new ModelToolResult("use-1", "result")
                }] }
            ]
        };

        var mapped = BedrockMessageMapper.ToRequest(request);

        Assert.Equal("nova", mapped.ModelId);
        Assert.Equal("system", Assert.Single(mapped.System).Text);
        Assert.Equal(new[] { "user", "assistant", "user" }, mapped.Messages.Select(x => x.Role.Value));
        Assert.Equal("use-1", mapped.Messages[1].Content[0].ToolUse.ToolUseId);
        Assert.Equal("payment-service", mapped.Messages[1].Content[0].ToolUse.Input.AsDictionary()["serviceName"].AsString());
        Assert.Equal("use-1", mapped.Messages[2].Content[0].ToolResult.ToolUseId);
        var schema = mapped.ToolConfig.Tools[0].ToolSpec.InputSchema.Json.AsDictionary();
        Assert.Equal("object", schema["type"].AsString());
        Assert.Equal("serviceName", Assert.Single(schema["required"].AsList()).AsString());
        Assert.Equal(512, mapped.InferenceConfig.MaxTokens);
        Assert.Equal(0.2f, mapped.InferenceConfig.Temperature);
    }

    [Fact]
    public void FromResponse_PreservesMixedContentUsageAndToolJsonTypes()
    {
        var response = new ConverseResponse
        {
            StopReason = StopReason.Tool_use,
            Usage = new TokenUsage { InputTokens = 12, OutputTokens = 3, TotalTokens = 15 },
            Output = new ConverseOutput
            {
                Message = new Message
                {
                    Role = ConversationRole.Assistant,
                    Content =
                [
                    new ContentBlock { Text = "checking" },
                    new ContentBlock { ToolUse = new ToolUseBlock
                    {
                        ToolUseId = "tool-id", Name = "example",
                        Input = new Document
                        {
                            { "name", "service" }, { "count", 12 }, { "active", true },
                            { "items", new Document(new Document[] { new("a"), new(2) }) },
                            { "nested", new Document { { "value", 1.5 } } }, { "missing", new Document() }
                        }
                    } }
                ]
                }
            }
        };

        var mapped = BedrockMessageMapper.FromResponse(response);
        var call = mapped.Output!.Message.Content[1].ToolUse!;
        Assert.Equal("checking", mapped.Output.Message.Content[0].Text);
        Assert.Equal("tool-id", call.ToolUseId);
        Assert.Equal("service", call.Input.GetProperty("name").GetString());
        Assert.Equal(12, call.Input.GetProperty("count").GetInt32());
        Assert.True(call.Input.GetProperty("active").GetBoolean());
        Assert.Equal(2, call.Input.GetProperty("items")[1].GetInt32());
        Assert.Equal(1.5, call.Input.GetProperty("nested").GetProperty("value").GetDouble());
        Assert.Equal(JsonValueKind.Null, call.Input.GetProperty("missing").ValueKind);
        Assert.Equal(new ModelUsage(12, 3, 15), mapped.Usage);
        Assert.Equal("tool_use", mapped.StopReason);
    }

    [Fact]
    public void CoreAndApplication_HaveNoProviderOrHttpDependencies()
    {
        foreach (var assembly in new[] { typeof(IModelInvoker).Assembly, typeof(EngineeringAnalysisWorkflow).Assembly })
        {
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), x =>
                x.Name!.StartsWith("AWSSDK", StringComparison.Ordinal) ||
                x.Name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) ||
                x.Name is "EngineeringIntelligence.Infrastructure" or "EngineeringIntelligence.AI.Bedrock" or "EngineeringIntelligence.Api");
        }
    }
}
