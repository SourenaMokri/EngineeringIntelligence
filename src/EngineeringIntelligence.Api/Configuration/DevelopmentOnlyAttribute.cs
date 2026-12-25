using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace EngineeringIntelligence.Api;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
internal sealed class DevelopmentOnlyAttribute : Attribute;

// Remove diagnostics from discovery, routing and documentation outside Development.
internal sealed class DevelopmentOnlyConvention(bool development) : IApplicationModelConvention
{
    public void Apply(ApplicationModel application)
    {
        if (development) return;
        foreach (var controller in application.Controllers.ToArray())
        {
            if (controller.Attributes.OfType<DevelopmentOnlyAttribute>().Any())
                application.Controllers.Remove(controller);
            else
                foreach (var action in controller.Actions.ToArray())
                    if (action.Attributes.OfType<DevelopmentOnlyAttribute>().Any())
                        controller.Actions.Remove(action);
        }
    }
}
