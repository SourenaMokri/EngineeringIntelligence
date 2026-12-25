using EngineeringIntelligence.Api.Contracts;

namespace EngineeringIntelligence.Api.Services;

public interface IMeetingSummaryService
{
    Task<MeetingSummaryResponse> SummariseAsync(
        MeetingSummaryRequest request,
        CancellationToken cancellationToken = default);
}