using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Hosting;

namespace EngineeringIntelligence.Infrastructure;

public sealed class DevelopmentTenantContext(IConfiguration configuration, IHostEnvironment environment) : ITenantContext
{
    private readonly Lazy<string> _tenantId = new(() =>
    {
        if (!environment.IsDevelopment())
            throw new InvalidOperationException("An authenticated tenant context must be configured outside Development.");
        var tenantId = configuration["Lab:TenantId"];
        if (string.IsNullOrWhiteSpace(tenantId))
            throw new InvalidOperationException("Lab:TenantId is required in Development.");
        return tenantId;
    });

    public string TenantId => _tenantId.Value;
}
