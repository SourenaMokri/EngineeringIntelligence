using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

// AsyncLocal pins the profile across parallel hybrid branches without leaking between operations.
public sealed class EmbeddingRetrievalContext(IEmbeddingVersionResolver resolver, IOptions<EmbeddingVersioningOptions> options)
{
    private readonly AsyncLocal<EmbeddingProfile?> _profile = new();
    public bool Enabled => options.Value.Enabled;
    public EmbeddingProfile? Profile => _profile.Value;
    public IDisposable Pin(EmbeddingProfile profile)
    {
        var previous = _profile.Value;
        _profile.Value = profile;
        return new Scope(() => _profile.Value = previous);
    }
    public Task<EmbeddingProfile> ResolveAsync(CancellationToken token)
        => Profile is { } profile ? Task.FromResult(profile) : resolver.GetActiveAsync(token);
    private sealed class Scope(Action restore) : IDisposable { public void Dispose() => restore(); }
}
