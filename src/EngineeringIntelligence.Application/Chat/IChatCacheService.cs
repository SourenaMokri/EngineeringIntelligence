namespace EngineeringIntelligence.Application;

public interface IChatCacheService
{
    Task<(string Response, bool Cached)> ChatAsync(string prompt, CancellationToken cancellationToken);
}
