using KiraTakip.Domain.Common;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace KiraTakip.Web.ModelBinding;

public class InvariantDecimalModelBinder : IModelBinder
{
    private readonly bool _isNullable;

    public InvariantDecimalModelBinder(bool isNullable) => _isNullable = isNullable;

    public Task BindModelAsync(ModelBindingContext ctx)
    {
        var result = ctx.ValueProvider.GetValue(ctx.ModelName);
        if (result == ValueProviderResult.None) return Task.CompletedTask;

        ctx.ModelState.SetModelValue(ctx.ModelName, result);
        var raw = result.FirstValue;

        if (string.IsNullOrWhiteSpace(raw))
        {
            ctx.Result = _isNullable
                ? ModelBindingResult.Success(null)
                : ModelBindingResult.Failed();
            return Task.CompletedTask;
        }

        var normalized = raw.Trim().Replace(" ", "");
        if (FlexibleDecimalParser.TryParse(normalized, out var value))
        {
            ctx.Result = ModelBindingResult.Success(value);
        }
        else
        {
            ctx.ModelState.TryAddModelError(ctx.ModelName, $"'{raw}' geçerli bir sayı değil.");
        }

        return Task.CompletedTask;
    }
}

public class InvariantDecimalModelBinderProvider : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        var t = context.Metadata.ModelType;
        if (t == typeof(decimal)) return new InvariantDecimalModelBinder(false);
        if (t == typeof(decimal?)) return new InvariantDecimalModelBinder(true);
        return null;
    }
}
