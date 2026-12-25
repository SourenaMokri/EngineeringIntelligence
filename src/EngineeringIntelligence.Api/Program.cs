using EngineeringIntelligence.AI.Bedrock;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAiCore(builder.Configuration);
builder.Services.AddApplication();
builder.Services.AddBedrockProvider(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApi(builder.Configuration, builder.Environment.IsDevelopment());
builder.AddObservability();

var app = builder.Build();
app.UseMiddleware<RequestCorrelationMiddleware>();
app.UseExceptionHandler();
app.UseWhen(context =>
    !context.Request.Path.StartsWithSegments("/api") &&
    !context.Request.Path.StartsWithSegments("/health") &&
    !context.Request.Path.StartsWithSegments("/openapi"),
    branch => branch.UseStatusCodePages());
app.UseRateLimiter();
app.MapControllers();
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});
if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.Run();

public partial class Program;
