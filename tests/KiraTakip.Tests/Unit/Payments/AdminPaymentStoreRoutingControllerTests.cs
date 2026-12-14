using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Payments;
using KiraTakip.Web.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace KiraTakip.Tests.Unit.Payments;

public class AdminPaymentStoreRoutingControllerTests
{
    private const int ChargeTypeId = 12;
    private const int RoutingId = 5;

    private sealed class MemoryTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }

    private sealed class FakeRoutingService(Exception? deactivateFailure, int? visibleChargeTypeId) : IPaymentStoreRoutingService
    {
        public Task<PaymentStoreRoutingIndexDataDto> GetManagementDataAsync(TableQuery query)
            => Task.FromResult(new PaymentStoreRoutingIndexDataDto());

        public Task UpsertAsync(UpsertPaymentStoreRoutingInput input) => Task.CompletedTask;

        public Task<int> DeactivateOverrideAsync(DeactivatePaymentStoreOverrideInput input)
        {
            Assert.Equal(RoutingId, input.RoutingId);
            return deactivateFailure is null ? Task.FromResult(ChargeTypeId) : Task.FromException<int>(deactivateFailure);
        }

        public Task<int?> GetOverrideChargeTypeIdAsync(GetPaymentStoreOverrideChargeTypeInput input)
        {
            Assert.Equal(RoutingId, input.RoutingId);
            return Task.FromResult(visibleChargeTypeId);
        }

        public Task<int?> GetDefaultStoreIdAsync(GetDefaultPaymentStoreInput input) => Task.FromResult<int?>(null);

        public Task<bool> HasUsableDefaultAsync(CheckUsableDefaultPaymentStoreInput input) => Task.FromResult(false);
    }

    private static AdminPaymentStoreRoutingController CreateController(Exception? failure = null, int? visibleChargeTypeId = null)
    {
        var httpContext = new DefaultHttpContext();
        return new AdminPaymentStoreRoutingController(new FakeRoutingService(failure, visibleChargeTypeId))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new MemoryTempDataProvider())
        };
    }

    [Fact]
    public async Task Deactivate_Success_ReturnsToIndexOfDeactivatedChargeType()
    {
        var result = await CreateController().Deactivate(RoutingId);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(AdminPaymentStoreRoutingController.Index), redirect.ActionName);
        Assert.Equal(ChargeTypeId, redirect.RouteValues!["chargeTypeId"]);
    }

    [Fact]
    public async Task Deactivate_SplitRejection_ReturnsToIndexOfVisibleRoutingChargeType()
    {
        var failure = new BusinessValidationException("StoreId", "Böler.", PaymentRoutingErrorCodes.SplitsLeases);
        var controller = CreateController(failure, visibleChargeTypeId: 34);

        var result = await controller.Deactivate(RoutingId);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(34, redirect.RouteValues!["chargeTypeId"]);
        Assert.Equal("Böler.", controller.TempData["Error"]);
    }

    [Fact]
    public async Task Deactivate_Failure_WhenRoutingNotVisible_ReturnsToParameterlessIndex()
    {
        var failure = new BusinessException("Yok.", ErrorType.NotFound, "PAYMENT_ROUTING_NOT_FOUND");

        var result = await CreateController(failure, visibleChargeTypeId: null).Deactivate(RoutingId);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(AdminPaymentStoreRoutingController.Index), redirect.ActionName);
        Assert.Null(redirect.RouteValues);
    }
}
