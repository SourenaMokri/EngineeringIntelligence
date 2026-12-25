using Amazon;
using Amazon.BedrockRuntime;
using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Api.Endpoints;
using EngineeringIntelligence.Api.Services;
using EngineeringIntelligence.Api.Tools;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.RateLimiting;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using System.Text.Json;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

const string serviceName = "engineering-intelligence-api";

var limits = builder.Configuration
    .GetSection("AiLimits")
    .Get<AiLimitOptions>() ?? new AiLimitOptions();

builder.Services.AddSingleton(limits);
builder.Services.AddSingleton<AiConcurrencyLimiter>();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode =
        StatusCodes.Status429TooManyRequests;

    options.AddTokenBucketLimiter("ai-api", limiter =>
    {
        limiter.TokenLimit = limits.RequestsPerMinute;

        limiter.TokensPerPeriod =
            limits.RequestsPerMinute;

        limiter.ReplenishmentPeriod =
            TimeSpan.FromMinutes(1);

        limiter.AutoReplenishment = true;

        limiter.QueueLimit = 0;

        limiter.QueueProcessingOrder =
            QueueProcessingOrder.OldestFirst;
    });

    options.OnRejected = async (context, ct) =>
    {
        AiCapacityMetrics.RateLimitRejections.Add(1);

        if (context.Lease.TryGetMetadata(
                MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers["Retry-After"] =
                Math.Ceiling(retryAfter.TotalSeconds).ToString();
        }

        await context.HttpContext.Response.WriteAsJsonAsync(
            new
            {
                error = "rate_limit_exceeded",
                message = "Too many AI requests."
            },
            ct);
    };
});

builder.Logging.AddOpenTelemetry(options =>
{
    options.SetResourceBuilder(
        ResourceBuilder.CreateDefault()
            .AddService(serviceName));

    options.IncludeFormattedMessage = true;
    options.IncludeScopes = true;
    options.ParseStateValues = true;

    options.AddOtlpExporter();
});

builder.Services
    .AddOpenTelemetry()
    .ConfigureResource(resource =>
        resource.AddService(serviceName))
    .WithTracing(tracing =>
    {
        tracing
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddSource(AiTelemetry.Name)
            .AddOtlpExporter();
    })
    .WithMetrics(metrics =>
    {
        metrics
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddRuntimeInstrumentation()
            .AddMeter(AiTelemetry.Name)
            .AddMeter(AiCapacityMetrics.MeterName)
            .AddView(
                "ai.operation.duration",
                new ExplicitBucketHistogramConfiguration
                {
                    Boundaries =
                    [
                        0.05, 0.1, 0.25, 0.5,
                        1, 2, 5, 10, 30, 60
                    ]
                })
            .AddOtlpExporter();
    });

builder.Services.AddExceptionHandler<AiExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services
    .AddOptions<BedrockOptions>()
    .BindConfiguration(BedrockOptions.SectionName)
    .Validate(
        options => !string.IsNullOrWhiteSpace(options.Region),
        "Bedrock region is required.")
    .Validate(
        options => !string.IsNullOrWhiteSpace(options.ChatModel),
        "Bedrock model is required.")
    .ValidateOnStart();

builder.Services.AddSingleton<IAmazonBedrockRuntime>(sp =>
{
    var options = sp
        .GetRequiredService<IOptions<BedrockOptions>>()
        .Value;

    var region = RegionEndpoint.GetBySystemName(
        options.Region);

    return new AmazonBedrockRuntimeClient(
        new AmazonBedrockRuntimeConfig
        {
            RegionEndpoint = region,
            MaxErrorRetry = 0
        });
});

builder.Services
    .AddOptions<AiResilienceOptions>()
    .BindConfiguration("AiResilience")
    .Validate(
        x => x.MaxRetryAttempts >= 1,
        "MaxRetryAttempts must be at least 1.")
    .Validate(
        x => x.AttemptTimeoutSeconds > 0 &&
             x.TotalTimeoutSeconds >= x.AttemptTimeoutSeconds,
        "Invalid timeout configuration.")
    .Validate(
        x => x.MinimumThroughput >= 2 &&
             x.FailureRatio > 0 &&
             x.FailureRatio <= 1,
        "Invalid circuit breaker configuration.")
    .ValidateOnStart();

builder.Services
    .AddOptions<ModelRoutingOptions>()
    .BindConfiguration("ModelRouting")
    .Validate(
        options => options.Models.Any(x => x.Enabled),
        "At least one model must be enabled.")
    .Validate(
        options => options.TotalTimeoutSeconds > 0,
        "TotalTimeoutSeconds must be positive.")
    .Validate(
        options => options.Models.All(x =>
            !string.IsNullOrWhiteSpace(x.Name) &&
            !string.IsNullOrWhiteSpace(x.ModelId)),
        "Model names and IDs are required.")
    .Validate(
        options => options.Models
            .Select(x => x.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count() == options.Models.Count,
        "Model names must be unique.")
    .ValidateOnStart();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(
        new System.Text.Json.Serialization.JsonStringEnumConverter());
});

builder.Services.AddSingleton<ModelCatalog>();
builder.Services.AddSingleton<RequestClassifier>();
builder.Services.AddSingleton<ModelRouter>();
builder.Services.AddSingleton<ModelInvokerRegistry>();

builder.Services.AddScoped<RoutedChatService>();

builder.Services.AddSingleton<AiJobStore>();

builder.Services.AddSingleton<AiJobQueue>(sp =>
{
    var configuration =
        sp.GetRequiredService<IConfiguration>();

    var capacity = configuration.GetValue<int>(
        "AiJobs:QueueCapacity", 100);

    return new AiJobQueue(capacity);
});

builder.Services.AddHostedService<AiJobWorker>();

builder.Services.AddHostedService<AiJobCleanupWorker>();

builder.Services
    .AddOptions<AiCostOptions>()
    .BindConfiguration("AiCostManagement")
    .Validate(x =>
        x.DailyBudgetUsd > 0 &&
        x.MonthlyBudgetUsd > 0 &&
        x.DefaultMaxOutputTokens > 0 &&
        x.Models.Count > 0 &&
        x.Models.All(m =>
            !string.IsNullOrWhiteSpace(m.ModelId) &&
            m.InputPricePerMillion > 0 &&
            m.OutputPricePerMillion > 0 &&
            m.InputReservationTokens > 0),
        "Invalid AI cost configuration.")
    .ValidateOnStart();

builder.Services.AddSingleton<AiCostCalculator>();
builder.Services.AddSingleton<AiOperationObserver>();
builder.Services.AddSingleton<CostAwareModelSelector>();
builder.Services.AddSingleton<AiUsageLedger>();
builder.Services.AddSingleton<MeteredBedrockExecutor>();

builder.Services.AddSingleton<AiResiliencePipeline>();
builder.Services.AddSingleton<
    IResilientBedrockInvoker,
    ResilientBedrockInvoker>();

builder.Services.AddScoped<
    IBedrockChatService,
    BedrockChatService>();

builder.Services.AddSingleton<
    IPromptProvider,
    FilePromptProvider>();

builder.Services.AddScoped<
    IMeetingSummaryService,
    MeetingSummaryService>();

builder.Services.AddSingleton<StructuredOutputParser>();
builder.Services.AddSingleton<MeetingSummaryValidator>();
builder.Services.AddScoped<StructuredMeetingService>();

builder.Services.AddScoped<
    IEngineeringAnalysisWorkflow,
    EngineeringAnalysisWorkflow>();

builder.Services.AddMemoryCache();

builder.Services
    .AddOptions<ConversationMemoryOptions>()
    .Bind(
        builder.Configuration.GetSection(
            "ConversationMemory"))
    .Validate(
        options =>
            options.MaxHistoryMessages >= 2 &&
            options.MaxHistoryMessages % 2 == 0 &&
            options.MaxHistoryTokens > 0 &&
            options.ExpirationMinutes > 0 &&
            options.MaxSummaryCharacters > 0,
        "Invalid conversation memory configuration.")
    .ValidateOnStart();

builder.Services.AddSingleton<
    IConversationStore,
    InMemoryConversationStore>();

builder.Services.AddSingleton<
    ITokenEstimator,
    TokenEstimator>();

builder.Services.AddSingleton<
    IConversationContextBuilder,
    ConversationContextBuilder>();

builder.Services.AddScoped<
    IConversationSummarizer,
    BedrockConversationSummarizer>();

builder.Services.AddScoped<
    IConversationService,
    ConversationService>();

builder.Services.AddScoped<ChatCacheService>();

builder.Services.AddSingleton<EngineeringTools>();
builder.Services.AddScoped<EngineeringToolExecutor>();

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<AiFailureSimulator>();
}

var app = builder.Build();

var capacityLimiter = app.Services.GetRequiredService<AiConcurrencyLimiter>();

AiCapacityMetrics.Meter.CreateObservableGauge(
    "ai.concurrency.active",
    () => limits.MaxConcurrentInvocations -
        (capacityLimiter.GetStatistics()?.CurrentAvailablePermits
            ?? limits.MaxConcurrentInvocations));

AiCapacityMetrics.Meter.CreateObservableGauge(
    "ai.concurrency.queued",
    () => capacityLimiter.GetStatistics()?.CurrentQueuedCount ?? 0L);

app.UseExceptionHandler();

app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (AiBudgetExceededException ex)
        when (!context.Response.HasStarted)
    {
        AiTelemetry.RecordBudgetRejection(ex.Simulated);

        context.Response.StatusCode =
            StatusCodes.Status429TooManyRequests;

        await context.Response.WriteAsJsonAsync(new
        {
            error = "ai_budget_exceeded",
            message = ex.Message,
            period = ex.Period,
            budgetUsd = ex.BudgetUsd,
            remainingUsd = ex.RemainingUsd,
            requestedCostUsd = ex.RequestedCostUsd
        });
    }
    catch (AiCapacityExceededException)
        when (!context.Response.HasStarted)
    {
        context.Response.StatusCode =
            StatusCodes.Status429TooManyRequests;

        await context.Response.WriteAsJsonAsync(
            new
            {
                error = "ai_capacity_exceeded",
                message = "The AI service is currently busy."
            },
            context.RequestAborted);
    }
});

app.UseRateLimiter();

app.MapAiJobEndpoints();

app.MapAiUsageEndpoints();

app.MapPost("/api/engineering/analyse",
    async (
        EngineeringAnalysisRequest request,
        IEngineeringAnalysisWorkflow workflow,
        CancellationToken cancellationToken) =>
    {
        if (string.IsNullOrWhiteSpace(request.Transcript))
        {
            return Results.BadRequest(new
            {
                Error = "Transcript is required."
            });
        }

        if (!Enum.IsDefined(request.Mode))
        {
            return Results.BadRequest(new
            {
                Error = "Invalid analysis mode."
            });
        }

        var result = await workflow.ExecuteAsync(
            request,
            cancellationToken);

        return Results.Ok(result);
    })
    .RequireRateLimiting("ai-api");

if (app.Environment.IsDevelopment())
{
    app.MapGet("/api/ai/limits/status",
        (AiConcurrencyLimiter limiter) =>
        {
            var statistics = limiter.GetStatistics();

            return Results.Ok(new
            {
                availablePermits =
                    statistics?.CurrentAvailablePermits,

                queuedRequests =
                    statistics?.CurrentQueuedCount,

                successfulLeases =
                    statistics?.TotalSuccessfulLeases,

                failedLeases =
                    statistics?.TotalFailedLeases
            });
        });

    app.MapPost("/api/ai/limits/concurrency-test",
        async (
            AiConcurrencyLimiter limiter,
            CancellationToken cancellationToken) =>
        {
            using var lease =
                await limiter.AcquireAsync(
                    cancellationToken);

            await Task.Delay(
                TimeSpan.FromSeconds(8),
                cancellationToken);

            return Results.Ok(new
            {
                message = "AI invocation completed"
            });
        });
}

if (app.Environment.IsDevelopment())
{
    app.MapPost("/api/ai/limits/test", () =>
    {
        return Results.Ok(new
        {
            message = "Request accepted"
        });
    })
    .RequireRateLimiting("ai-api");
}

app.MapGet("/api/ai/models",
    (ModelCatalog catalog) =>
    {
        return Results.Ok(catalog.GetAll());
    });

app.MapPost("/api/ai/routing/preview",
    IResult (RoutedChatRequest request,
             ModelRouter router) =>
    {
        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return Results.BadRequest(
                new { error = "Message is required." });
        }

        try
        {
            return Results.Ok(router.Route(request));
        }
        catch (NoEligibleModelException ex)
        {
            return Results.UnprocessableEntity(
                new { error = ex.Message });
        }
    });

app.MapPost("/api/ai/chat/routed",
    async Task<IResult> (
        RoutedChatRequest request,
        RoutedChatService service,
        CancellationToken cancellationToken) =>
    {
        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return Results.BadRequest(
                new { error = "Message is required." });
        }

        if (request.RequiresTools ||
            request.RequiresImages ||
            request.RequiresStreaming)
        {
            return Results.BadRequest(new
            {
                error = "This endpoint currently supports text-only chat. " +
                        "Use routing preview to test other capabilities."
            });
        }

        try
        {
            var response = await service.ChatAsync(
                request,
                cancellationToken);

            return Results.Ok(response);
        }
        catch (NoEligibleModelException ex)
        {
            return Results.UnprocessableEntity(
                new { error = ex.Message });
        }
    })
    .RequireRateLimiting("ai-api");

if (app.Environment.IsDevelopment())
{
    app.MapPost("/api/ai/routing/simulate-fallback",
        async Task<IResult> (
            RoutedChatRequest request,
            RoutedChatService service,
            IOptions<ModelRoutingOptions> options,
            CancellationToken cancellationToken) =>
        {
            if (!options.Value.SimulationMode)
            {
                return Results.BadRequest(new
                {
                    error = "Simulation mode must be enabled."
                });
            }

            if (string.IsNullOrWhiteSpace(request.Message))
            {
                return Results.BadRequest(new
                {
                    error = "Message is required."
                });
            }

            try
            {
                var response = await service.ChatAsync(
                    request,
                    cancellationToken,
                    simulatePrimaryFailure: true);

                return Results.Ok(response);
            }
            catch (NoEligibleModelException ex)
            {
                return Results.UnprocessableEntity(
                    new { error = ex.Message });
            }
        });
}

if (app.Environment.IsDevelopment())
{
    app.MapPost(
        "/api/ai/resilience/simulate/{scenario}",
        async (
            string scenario,
            AiFailureSimulator simulator,
            CancellationToken cancellationToken) =>
        {
            var result = await simulator.RunAsync(
                scenario.ToLowerInvariant(),
                cancellationToken);

            return Results.Ok(result);
        });
}

app.MapPost(
    "/api/ai/conversations",
    (IConversationService service) =>
    {
        var conversation = service.Create();

        return Results.Created(
            $"/api/ai/conversations/{conversation.ConversationId}",
            conversation);
    });

app.MapPost(
    "/api/ai/conversations/{conversationId:guid}/messages",
    async (
        Guid conversationId,
        ConversationChatRequest request,
        IConversationService service,
        CancellationToken cancellationToken) =>
    {
        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return Results.BadRequest(new
            {
                error = "Message is required."
            });
        }

        if (request.Message.Length > 10000)
        {
            return Results.BadRequest(new
            {
                error = "Message exceeds 10,000 characters."
            });
        }

        var response = await service.SendMessageAsync(
            conversationId,
            request.Message,
            cancellationToken);

        return response is null
            ? Results.NotFound(new
            {
                error = "Conversation not found or expired."
            })
            : Results.Ok(response);
    })
    .RequireRateLimiting("ai-api");

app.MapGet(
    "/api/ai/conversations/{conversationId:guid}",
    async (
        Guid conversationId,
        IConversationService service,
        CancellationToken cancellationToken) =>
    {
        var history = await service.GetHistoryAsync(
            conversationId,
            cancellationToken);

        return history is null
            ? Results.NotFound(new
            {
                error = "Conversation not found or expired."
            })
            : Results.Ok(history);
    });

app.MapDelete(
    "/api/ai/conversations/{conversationId:guid}",
    (
        Guid conversationId,
        IConversationService service) =>
    {
        service.Delete(conversationId);

        return Results.NoContent();
    });

app.MapGet("/health", () => Results.Ok(
    new { Status = "Healthy" }));

app.MapPost("/api/ai/chat", async Task<IResult> (
    ChatRequest request,
    IBedrockChatService chatService,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Prompt))
    {
        return Results.BadRequest(
            new { Error = "Prompt is required." });
    }

    var response = await chatService.ChatAsync(
        request.Prompt,
        cancellationToken);

    return Results.Ok(response);
})
.RequireRateLimiting("ai-api");

app.MapPost(
    "/api/meetings/summarise",
    async (
        MeetingSummaryRequest request,
        IMeetingSummaryService service,
        CancellationToken cancellationToken) =>
    {
        if (string.IsNullOrWhiteSpace(request.Transcript))
        {
            return Results.BadRequest(new
            {
                Error = "Meeting transcript is required."
            });
        }

        if (request.Transcript.Length > 20_000)
        {
            return Results.BadRequest(new
            {
                Error = "Transcript exceeds 20,000 characters."
            });
        }

        if (request.PromptVersion is not ("v1" or "v2"))
        {
            return Results.BadRequest(new
            {
                Error = "Supported versions are v1 and v2."
            });
        }

        var response = await service.SummariseAsync(
            request,
            cancellationToken);

        return Results.Ok(response);
    })
    .RequireRateLimiting("ai-api")
    .WithName("SummariseMeeting")
    .WithTags("Meetings");

if (app.Environment.IsDevelopment())
{
    app.MapGet(
        "/api/debug/meeting-schema",
        (StructuredOutputParser parser) =>
        {
            var schema = parser
                .GenerateSchema<StructuredMeetingSummary>();

            return Results.Content(
                schema,
                "application/schema+json");
        });
}

app.MapPost(
    "/api/meetings/summarise/structured",
    async (
        StructuredMeetingRequest request,
        StructuredMeetingService service,
        CancellationToken cancellationToken) =>
    {
        if (string.IsNullOrWhiteSpace(request.Transcript))
        {
            return Results.BadRequest(new
            {
                error = "Transcript is required."
            });
        }

        try
        {
            var result = await service.SummariseAsync(
                request.Transcript,
                cancellationToken);

            return Results.Ok(result);
        }
        catch (System.Text.Json.JsonException)
        {
            return Results.Problem(
                title: "Invalid model output",
                detail: "The model returned an invalid JSON contract.",
                statusCode: StatusCodes.Status502BadGateway);
        }
        catch (InvalidDataException)
        {
            return Results.Problem(
                title: "Output validation failed",
                detail: "The generated summary failed validation.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    })
    .RequireRateLimiting("ai-api")
    .WithName("SummariseMeetingStructured")
    .WithTags("Meetings");

app.MapPost("/api/ai/chat/stream", async (
    ChatRequest request,
    IBedrockChatService chatService,
    HttpContext context,
    ILogger<Program> logger,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Prompt))
    {
        context.Response.StatusCode =
            StatusCodes.Status400BadRequest;

        await context.Response.WriteAsJsonAsync(
            new { error = "Prompt is required." },
            cancellationToken);

        return;
    }

    context.Response.ContentType = "text/event-stream";
    context.Response.Headers.CacheControl = "no-cache";
    context.Response.Headers["X-Accel-Buffering"] = "no";

    const string systemPrompt =
        "You are a helpful engineering assistant.";

    try
    {
        var stream = chatService.StreamChatAsync(
            systemPrompt,
            request.Prompt,
            cancellationToken);

        await foreach (var item in stream)
        {
            var json = JsonSerializer.Serialize(
                item,
                JsonSerializerOptions.Web);

            await context.Response.WriteAsync(
                $"event: {item.EventType}\n" +
                $"data: {json}\n\n",
                cancellationToken);

            await context.Response.Body.FlushAsync(
                cancellationToken);
        }
    }
    catch (OperationCanceledException)
        when (cancellationToken.IsCancellationRequested)
    {
        logger.LogInformation(
            "Streaming request cancelled by client.");
    }
    catch (AiCapacityExceededException)
        when (!context.Response.HasStarted)
    {
        throw;
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Streaming request failed.");

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode =
                StatusCodes.Status502BadGateway;

            await context.Response.WriteAsJsonAsync(
                new { error = "Bedrock streaming failed." },
                cancellationToken);

            return;
        }

        await context.Response.WriteAsync(
            "event: error\n" +
            "data: {\"error\":\"Streaming interrupted.\"}\n\n",
            cancellationToken);

        await context.Response.Body.FlushAsync(
            cancellationToken);
    }
})
.RequireRateLimiting("ai-api");

app.MapPost("/api/ai/chat/cached", async (
    ChatRequest request,
    ChatCacheService cacheService,
    ILogger<Program> logger,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Prompt))
    {
        return Results.BadRequest(new
        {
            error = "Prompt is required."
        });
    }

    if (request.Prompt.Length > 4000)
    {
        return Results.BadRequest(new
        {
            error = "Prompt exceeds 4000 characters."
        });
    }

    try
    {
        var result = await cacheService.ChatAsync(
            request.Prompt,
            cancellationToken);

        return Results.Ok(new
        {
            response = result.Response,
            cached = result.Cached
        });
    }
    catch (InvalidOperationException ex)
    {
        logger.LogWarning(ex, "Cached chat request failed.");

        return Results.Problem(
            detail: "A complete response could not be generated.",
            statusCode: StatusCodes.Status502BadGateway);
    }
})
.RequireRateLimiting("ai-api");

app.MapPost(
    "/api/ai/chat/tools",
    async (
        ToolChatRequest request,
        IBedrockChatService chatService,
        CancellationToken cancellationToken) =>
    {
        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return Results.BadRequest(new
            {
                Error = "Message is required."
            });
        }

        if (request.Message.Length > 4000)
        {
            return Results.BadRequest(new
            {
                Error = "Message cannot exceed 4000 characters."
            });
        }

        try
        {
            var response =
                await chatService.ChatWithToolsAsync(
                    request.Message,
                    cancellationToken);

            return Results.Ok(response);
        }
        catch (InvalidOperationException)
        {
            return Results.Problem(
                title: "AI processing failed",
                detail: "The tool interaction could not be completed.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    })
    .RequireRateLimiting("ai-api")
    .WithName("ChatWithTools")
    .WithTags("AI");

app.Run();
