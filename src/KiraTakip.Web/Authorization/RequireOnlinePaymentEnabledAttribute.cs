using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Payments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace KiraTakip.Web.Authorization;

// Payment.OnlinePaymentEnabled kapalıyken mağaza, ödeme yönlendirmesi, banka hareketleri ve kartla ödeme adresleri 404 döner.
public class RequireOnlinePaymentEnabledAttribute : ActionFilterAttribute
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var policy = context.HttpContext.RequestServices.GetRequiredService<IOperationalPolicyProvider>();
        if (!policy.IsOnlinePaymentEnabled())
        {
            context.Result = new NotFoundResult();
            return;
        }
        base.OnActionExecuting(context);
    }
}
