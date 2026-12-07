using System.Reflection;
using KiraTakip.Models.Settings;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Web.Authorization;
using KiraTakip.Web.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Tests;

public class RequireOnlinePaymentEnabledAttributeTests
{
    [Fact]
    public void Disabled_ShouldReturnNotFound()
    {
        var context = CreateContext(onlinePaymentEnabled: false);

        new RequireOnlinePaymentEnabledAttribute().OnActionExecuting(context);

        Assert.IsType<NotFoundResult>(context.Result);
    }

    [Fact]
    public void Enabled_ShouldLetActionRun()
    {
        var context = CreateContext(onlinePaymentEnabled: true);

        new RequireOnlinePaymentEnabledAttribute().OnActionExecuting(context);

        Assert.Null(context.Result);
    }

    [Theory]
    [InlineData(typeof(AdminStoreController))]
    [InlineData(typeof(AdminPaymentStoreRoutingController))]
    [InlineData(typeof(BankTransactionController))]
    public void StoreRoutingAndBankControllers_ShouldBeClosedWhenDisabled(Type controller)
        => Assert.NotNull(controller.GetCustomAttribute<RequireOnlinePaymentEnabledAttribute>());

    [Fact]
    public void TenantCharge_ShouldCloseOnlyStartingOnlinePayment()
    {
        var type = typeof(TenantChargeController);

        Assert.Null(type.GetCustomAttribute<RequireOnlinePaymentEnabledAttribute>());
        Assert.NotNull(type.GetMethod(nameof(TenantChargeController.StartOnlinePayment))!
            .GetCustomAttribute<RequireOnlinePaymentEnabledAttribute>());
        // Ayar kapatılmadan önce başlamış kart ödemesinin dönüşü tamamlanabilmeli.
        Assert.Null(type.GetMethod(nameof(TenantChargeController.OnlinePaymentReturn))!
            .GetCustomAttribute<RequireOnlinePaymentEnabledAttribute>());
    }

    private static ActionExecutingContext CreateContext(bool onlinePaymentEnabled)
    {
        var services = new ServiceCollection()
            .AddSingleton<IOperationalPolicyProvider>(new TestOperationalPolicyProvider(
                new OperationalPolicySettings { OnlinePaymentEnabled = onlinePaymentEnabled }))
            .BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        return new ActionExecutingContext(
            actionContext, new List<IFilterMetadata>(), new Dictionary<string, object?>(), controller: new object());
    }
}
