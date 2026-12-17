using Castle.DynamicProxy;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Models.Dtos.Tenant;
using KiraTakip.Models.Enums;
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

public class TenantControllerFormTests
{
    private static readonly ProxyGenerator Generator = new();

    private sealed class RecordingInterceptor(
        Func<string, object?[], object?> resultFor,
        List<(string Method, object?[] Arguments)> calls) : IInterceptor
    {
        public void Intercept(IInvocation invocation)
        {
            calls.Add((invocation.Method.Name, invocation.Arguments));
            var value = resultFor(invocation.Method.Name, invocation.Arguments);
            var returnType = invocation.Method.ReturnType;
            if (returnType == typeof(Task))
            {
                invocation.ReturnValue = Task.CompletedTask;
                return;
            }

            var result = returnType.GetGenericArguments()[0];
            value ??= result.IsValueType || result.GetConstructor(Type.EmptyTypes) == null
                ? null
                : Activator.CreateInstance(result);
            invocation.ReturnValue = typeof(Task)
                .GetMethod(nameof(Task.FromResult))!
                .MakeGenericMethod(result)
                .Invoke(null, [value]);
        }
    }

    private sealed class Harness
    {
        public List<(string Method, object?[] Arguments)> Calls { get; } = [];
        public TenantController Controller { get; }

        public Harness(
            TenantDetailsDto? tenant = null,
            List<DocumentTypeDto>? documentTypes = null,
            bool canInvite = true)
        {
            T Stub<T>(Func<string, object?[], object?> resultFor) where T : class
                => Generator.CreateInterfaceProxyWithoutTarget<T>(new RecordingInterceptor(resultFor, Calls));

            Controller = new TenantController(
                Stub<ITenantService>((method, _) => method switch
                {
                    "GetDetailsAsync" => tenant,
                    "GenerateTenantNoAsync" => "KRC-0001",
                    "SaveAsync" => new CreatedTenantDto(tenant?.Id ?? 9, "Test"),
                    _ => null
                }),
                Stub<ILeaseService>((_, _) => null),
                Stub<IDocumentService>((method, _) => method == "GetTypesAsync" ? documentTypes : null),
                Stub<ITenantUserService>((_, _) => null),
                Stub<ITenantCategoryService>((_, _) => null),
                Stub<ISectorService>((_, _) => null),
                Stub<ICurrentUserPermissionService>((method, _) => method == "HasPermissionAsync" ? canInvite : null))
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
        }
    }

    private static DocumentTypeDto MakeType(int id, DocumentTenantScope scope)
        => new(id, $"Belge {id}", null, DocumentOwnerType.Tenant, true, "pdf", 5, id, true, false, scope);

    private static TenantDetailsDto Tenant(TenantType type) => new()
    {
        Id = 5,
        Type = type,
        TenantNo = "KRC-5",
        Name = "Ayşe Yılmaz",
        TaxNo = "10000000146",
        Phone = "0532",
        Email = "a@b.co",
        TenantCategoryId = 2
    };

    [Fact]
    public async Task Form_New_BuildsCreateModeWithTuzelDefaultAndAllDocumentTypes()
    {
        var types = new List<DocumentTypeDto>
        {
            MakeType(1, DocumentTenantScope.Hepsi),
            MakeType(2, DocumentTenantScope.Tuzel),
            MakeType(3, DocumentTenantScope.Gercek)
        };
        var harness = new Harness(documentTypes: types);

        var result = await harness.Controller.Form();

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("Form", view.ViewName);
        var model = Assert.IsType<TenantFormViewModel>(view.Model);
        Assert.False(model.IsEdit);
        Assert.Null(model.Id);
        Assert.Equal(TenantType.Tuzel, model.Type);
        Assert.Equal("KRC-0001", model.TenantNo);
        Assert.Equal(3, model.DocumentTypes.Count);
        Assert.True(model.CanInviteInitialRepresentative);
        var typeQuery = harness.Calls.Single(call => call.Method == "GetTypesAsync").Arguments.Cast<GetDocumentTypesInput>().Single();
        Assert.Null(typeQuery.TenantType);
    }

    [Theory]
    [InlineData(TenantType.Tuzel)]
    [InlineData(TenantType.Gercek)]
    public async Task Form_Edit_BuildsEditModeWithStoredType(TenantType type)
    {
        var harness = new Harness(tenant: Tenant(type));

        var result = await harness.Controller.Form(5);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("Form", view.ViewName);
        var model = Assert.IsType<TenantFormViewModel>(view.Model);
        Assert.True(model.IsEdit);
        Assert.Equal(5, model.Id);
        Assert.Equal(type, model.Type);
        Assert.Equal("KRC-5", model.TenantNo);
        Assert.Equal("Ayşe Yılmaz", model.Name);
    }

    [Theory]
    [InlineData(TenantType.Tuzel)]
    [InlineData(TenantType.Gercek)]
    public async Task Details_FiltersDocumentTypesByTenantType(TenantType type)
    {
        var harness = new Harness(tenant: Tenant(type));

        await harness.Controller.Details(5);

        var typeQuery = harness.Calls.Single(call => call.Method == "GetTypesAsync").Arguments.Cast<GetDocumentTypesInput>().Single();
        Assert.Equal(DocumentOwnerType.Tenant, typeQuery.TargetEntity);
        Assert.Equal(type, typeQuery.TenantType);
    }

    [Theory]
    [InlineData(TenantType.Tuzel)]
    [InlineData(TenantType.Gercek)]
    public async Task Save_Edit_CarriesTypeAndIdToService(TenantType type)
    {
        var harness = new Harness(tenant: Tenant(type));
        var form = new TenantFormViewModel
        {
            Id = 5,
            Type = type,
            TenantNo = "KRC-5",
            Name = "Ayşe Yılmaz",
            TaxNo = "10000000146",
            Phone = "0532",
            Email = "a@b.co",
            TenantCategoryId = 2
        };

        var result = await harness.Controller.Save(form);

        Assert.IsType<RedirectToActionResult>(result);
        var input = harness.Calls.Single(call => call.Method == "SaveAsync").Arguments.Cast<SaveTenantInput>().Single();
        Assert.Equal(5, input.TenantId);
        Assert.Equal(type, input.Type);
    }
}
