using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Infrastructure;

public sealed class DevelopmentCacheIdentityContext(ITenantContext tenant, IHostEnvironment environment,
    IOptions<SemanticCacheOptions> options) : ICacheIdentityContext
{
    public CacheIdentity Identity => environment.IsDevelopment()
        ? new(tenant.TenantId, options.Value.DevelopmentUserId, options.Value.PermissionVersion)
        : throw new InvalidOperationException("An authenticated cache identity must be registered outside Development.");
}
