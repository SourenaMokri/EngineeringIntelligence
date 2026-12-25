using EngineeringIntelligence.AI.Bedrock;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api;
using EngineeringIntelligence.Api.Endpoints;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAiCore(builder.Configuration);
builder.Services.AddApplication();
builder.Services.AddBedrockProvider(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApi(builder.Configuration, builder.Environment.IsDevelopment());
builder.AddObservability();

var app = builder.Build();
app.UseExceptionHandler();
app.UseCorrelation();
app.UseRateLimiter();
app.MapAiJobEndpoints();
app.MapAiUsageEndpoints();
app.MapEngineeringAnalysisEndpoints();
app.MapDiagnosticsEndpoints();
app.MapRoutingEndpoints();
app.MapChatEndpoints();
app.MapConversationsEndpoints();
app.MapHealthEndpoints();
app.MapMeetingsEndpoints();
app.Run();

public partial class Program;
