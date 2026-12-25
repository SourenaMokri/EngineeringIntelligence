using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Api.Contracts;

public sealed record ApiError(string Error);
public sealed record HealthResponse(string Status);
public sealed record CachedChatResponse(string Response, bool Cached);
public sealed record MessageResponse(string Message);
public sealed record JobSubmissionResponse(
    Guid JobId, string Status, DateTimeOffset CreatedAt, string StatusUrl, string ResultUrl);
public sealed record JobResultResponse(Guid JobId, string Status, double? DurationMs, RoutedChatResponse? Result);
public sealed record JobErrorResponse(Guid JobId, string Status, string? Error);
public sealed record JobCancellationError(string Error, string Status);
public sealed record JobQueueRejection(string Error, int RetryAfterSeconds);
public sealed record CapacityStatusResponse(
    long? AvailablePermits, long? QueuedRequests, long? SuccessfulLeases, long? FailedLeases);
