using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace EngineeringIntelligence.Api;

// Preserve the previous optional scalar query contract: absent is null, but an
// empty/invalid value or a comma-joined set of repeated values is a binding error.
internal sealed class OptionalQueryParameterBinderProvider : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        var type = Nullable.GetUnderlyingType(context.Metadata.ModelType);
        return context.BindingInfo.BindingSource == BindingSource.Query && (type == typeof(bool) || type == typeof(int))
            ? new OptionalQueryParameterBinder(type)
            : null;
    }

    private sealed class OptionalQueryParameterBinder(Type type) : IModelBinder
    {
        public Task BindModelAsync(ModelBindingContext context)
        {
            var supplied = context.ValueProvider.GetValue(context.ModelName);
            if (supplied == ValueProviderResult.None)
            {
                context.Result = ModelBindingResult.Success(null);
                return Task.CompletedTask;
            }

            context.ModelState.SetModelValue(context.ModelName, supplied);
            var text = supplied.Values.ToString();
            if (type == typeof(bool) && bool.TryParse(text, out var boolean))
                context.Result = ModelBindingResult.Success(boolean);
            else if (type == typeof(int) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
                context.Result = ModelBindingResult.Success(integer);
            else
            {
                context.ModelState.TryAddModelError(context.ModelName, "Invalid query parameter.");
                context.Result = ModelBindingResult.Failed();
            }
            return Task.CompletedTask;
        }
    }
}
