using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EngineeringIntelligence.Api;

// Minimal API JSON results ignored Accept negotiation. Keep that contract for
// controller DTOs while preserving ProblemDetails, raw schema content and SSE.
internal sealed class JsonResponseContentTypeFilter : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult result && result.Value is not ProblemDetails)
        {
            result.ContentTypes.Clear();
            result.ContentTypes.Add("application/json");
        }
    }

    public void OnResultExecuted(ResultExecutedContext context) { }
}
