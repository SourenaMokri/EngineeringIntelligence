
namespace EngineeringIntelligence.Application;

public interface IMeetingSummaryService
{
    Task<MeetingSummaryResponse> SummariseAsync(
        MeetingSummaryRequest request,
        CancellationToken cancellationToken = default);
}
