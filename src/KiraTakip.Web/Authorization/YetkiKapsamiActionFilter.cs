using KiraTakip.Services.Interfaces.Identity;
using Microsoft.AspNetCore.Mvc.Filters;
using System.Security.Claims;

namespace KiraTakip.Web.Authorization;

public class YetkiKapsamiActionFilter : IAsyncActionFilter
{
    private readonly IPermissionScopeCache _cache;
    private readonly IPermissionScopeInitializer _initializer;

    public YetkiKapsamiActionFilter(IPermissionScopeCache cache, IPermissionScopeInitializer initializer)
    {
        _cache = cache;
        _initializer = initializer;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        var skip = context.ActionDescriptor.EndpointMetadata.OfType<SkipPermissionScopeAttribute>().Any();

        if (!skip && user.Identity?.IsAuthenticated == true)
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrEmpty(userId))
            {
                var initializedUserId = _initializer.InitializedUserId;
                if (initializedUserId == null)
                {
                    var dto = await _cache.GetAsync(userId);
                    _initializer.InitializeUser(userId, dto);
                }
                else if (!string.Equals(initializedUserId, userId, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Yetki kapsamı farklı bir kullanıcı için başlatılmış.");
                }
            }
        }

        await next();
    }
}
