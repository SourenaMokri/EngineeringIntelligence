using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/ai")]
public sealed class ModelsController(ModelCatalog catalog, ModelRouter router) : ControllerBase
{
    [HttpGet("models")]
    public ActionResult<IReadOnlyList<ModelDefinition>> Models() => Ok(catalog.GetAll());

    [HttpPost("routing/preview")]
    [ProducesResponseType<ModelRoutingDecision>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status422UnprocessableEntity)]
    public ActionResult<ModelRoutingDecision> Preview([FromBody] RoutedChatRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Message)) return BadRequest(new ApiError("Message is required."));
        try { return Ok(router.Route(request)); }
        catch (NoEligibleModelException ex) { return UnprocessableEntity(new ApiError(ex.Message)); }
    }

}
