using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Tests;

internal sealed class TestTenantContext(string tenantId = "tenant-a") : ITenantContext
{
    public string TenantId { get; set; } = tenantId;
}
