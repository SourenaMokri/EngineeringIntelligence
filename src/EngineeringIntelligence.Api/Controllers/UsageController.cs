using EngineeringIntelligence.AI.Core;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/ai/usage")]
public sealed class UsageController(AiUsageLedger ledger, IOptions<AiCostOptions> options) : ControllerBase
{
    [HttpGet("summary")]
    public ActionResult<AiUsageReport> Summary([FromQuery] bool? simulated) => Ok(ledger.GetReport(simulated ?? false));

    [HttpGet("records")]
    public ActionResult<IReadOnlyList<AiUsageRecord>> Records([FromQuery] bool? simulated, [FromQuery] int? limit)
        => Ok(ledger.GetRecords(simulated ?? false, limit ?? 100));

    [HttpGet("pricing")]
    public ActionResult<IReadOnlyList<ModelPricing>> Pricing() => Ok(options.Value.Models);
}
