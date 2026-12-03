using Castle.DynamicProxy;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Tenant;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Tenants;
using KiraTakip.Web.Authorization;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests.Unit.Tenants;

public class TenantControllerErrorMappingTests
{
    private static readonly ProxyGenerator Generator = new();

    private sealed class StubInterceptor(Func<string, Exception?> failureFor) : IInterceptor
    {
        public void Intercept(IInvocation invocation)
        {
            var failure = failureFor(invocation.Method.Name);
            var returnType = invocation.Method.ReturnType;
            if (failure != null)
            {
                invocation.ReturnValue = returnType == typeof(Task)
                    ? Task.FromException(failure)
                    : typeof(Task)
                        .GetMethod(nameof(Task.FromException), 1, [typeof(Exception)])!
                        .MakeGenericMethod(returnType.GetGenericArguments()[0])
                        .Invoke(null, [failure]);
                return;
            }

            if (returnType == typeof(Task))
            {
                invocation.ReturnValue = Task.CompletedTask;
            }
            else if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var result = returnType.GetGenericArguments()[0];
                var value = result.IsValueType || result.GetConstructor(Type.EmptyTypes) == null
                    ? null
                    : Activator.CreateInstance(result);
                invocation.ReturnValue = typeof(Task)
                    .GetMethod(nameof(Task.FromResult))!
                    .MakeGenericMethod(result)
                    .Invoke(null, [value]);
            }
        }
    }

    private static T Stub<T>(Func<string, Exception?>? failureFor = null) where T : class
        => Generator.CreateInterfaceProxyWithoutTarget<T>(new StubInterceptor(failureFor ?? (_ => null)));

    private static TenantController CreateController(BusinessValidationException failure)
        => new(
            Stub<ITenantService>(method => method is "CreateAsync" or "UpdateAsync"
                ? failure
                : null),
            Stub<ILeaseService>(),
            Stub<IDocumentService>(),
            Stub<ITenantUserService>(),
            Stub<ITenantCategoryService>(),
            Stub<ISectorService>(),
            Stub<ICurrentUserContext>(),
            Stub<ICurrentUserPermissionService>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

    private static TenantFormViewModel Form() => new()
    {
        Id = 5,
        TenantNo = "KRC-1",
        Name = "Test",
        TaxNo = "1234567890",
        TaxOffice = "VD",
        Phone = "",
        Email = "a@b.co",
        Address = "Adres",
        TenantCategoryId = 1,
        SectorId = 1
    };

    [Fact]
    public async Task Edit_ServiceFieldError_LandsUnderSameFormField()
    {
        var failure = new BusinessValidationException("Phone", "Telefon zorunludur.", "Tenant.PhoneRequired");
        var controller = CreateController(failure);

        var result = await controller.Edit(5, Form());

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.TryGetValue("Phone", out var entry));
        Assert.Equal("Telefon zorunludur.", entry!.Errors.Single().ErrorMessage);
    }

    [Fact]
    public async Task Create_ServiceFieldError_LandsUnderSameFormField()
    {
        var failure = new BusinessValidationException("TaxOffice", "Vergi Dairesi zorunludur.", "Tenant.TaxOfficeRequired");
        var controller = CreateController(failure);

        var result = await controller.Create(Form());

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.TryGetValue("TaxOffice", out var entry));
        Assert.Equal("Vergi Dairesi zorunludur.", entry!.Errors.Single().ErrorMessage);
    }
}
