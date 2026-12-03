using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Charge;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Security.Claims;

namespace KiraTakip.Tests.Unit.Payments;

public class PaymentControllerErrorMappingTests
{

    private sealed class ThrowingPaymentService(BusinessValidationException failure) : IPaymentService
    {
        public Task<List<PaymentListItemDto>> GetAllAsync(GetPaymentsInput input) => throw new NotSupportedException();
        public Task<PagedResult<PaymentListItemDto>> GetPagedAsync(GetPagedPaymentsInput input) => throw new NotSupportedException();
        public Task<PaymentDetailDto?> GetByIdAsync(GetPaymentByIdInput input) => throw new NotSupportedException();
        public Task<ChargeDetailDto> GetCreationContextAsync(GetPaymentCreationContextInput input)
            => Task.FromResult(new ChargeDetailDto());
        public Task<int> CreateAsync(CreatePaymentInput input) => Task.FromException<int>(failure);
        public Task ReportTenantPaymentAsync(ReportTenantPaymentInput input) => throw new NotSupportedException();
        public Task ApproveAsync(ApprovePaymentInput input) => throw new NotSupportedException();
        public Task RejectAsync(RejectPaymentInput input) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Create_ServiceFieldError_LandsUnderSameFormField()
    {
        var failure = new BusinessValidationException("ChargeLineItemId", "Kalem seçilmelidir.", "Payment.ChargeLineItemRequired");
        var userManager = new UserManager<ApplicationUser>(
            new Castle.DynamicProxy.ProxyGenerator().CreateInterfaceProxyWithoutTarget<IUserStore<ApplicationUser>>(), Options.Create(new IdentityOptions()), new PasswordHasher<ApplicationUser>(),
            [], [], new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(), null!,
            NullLogger<UserManager<ApplicationUser>>.Instance);
        var controller = new PaymentController(
            new ThrowingPaymentService(failure), null!, userManager, TestBusinessClock.Create())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, "u1")], "test"))
                }
            }
        };

        var result = await controller.Create(new CreatePaymentViewModel
        {
            ChargeId = 1,
            PaymentDate = new DateTime(2026, 2, 1),
            Amount = 10m
        });

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.TryGetValue("ChargeLineItemId", out var entry));
        Assert.Equal("Kalem seçilmelidir.", entry!.Errors.Single().ErrorMessage);
    }
}
