using EngineeringIntelligence.Api.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("health")]
public sealed class HealthController : ControllerBase
{
    [HttpGet]
    public ActionResult<HealthResponse> Get() => Ok(new HealthResponse("Healthy"));
}
