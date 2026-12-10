using KiraTakip.Authorization;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Extensions;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Tenants;
using KiraTakip.Web.Validators;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using KiraTakip.Models.Dtos.TenantUser;
using KiraTakip.Web.Authorization;

namespace KiraTakip.Tests;

public class TenantUserValidationTests
{
    [Fact]
    public void InvitationValidator_ShouldRejectInvalidLengthsRoleAndSpaces()
    {
        var result = new TenantInvitationFormViewModelValidator().Validate(
            new TenantInvitationFormViewModel
            {
                Email = new string('a', 250) + "@test.com",
                FullName = new string('a', 201),
                RoleId = 0,
                SpaceIds = [1, 1]
            });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Field == nameof(TenantInvitationFormViewModel.Email));
        Assert.Contains(result.Errors, error => error.Field == nameof(TenantInvitationFormViewModel.FullName));
        Assert.Contains(result.Errors, error => error.Field == nameof(TenantInvitationFormViewModel.RoleId));
        Assert.Contains(result.Errors, error => error.Field == nameof(TenantInvitationFormViewModel.SpaceIds));
    }

    [Fact]
    public void EditValidator_ShouldUseProjectIValidatorInfrastructure()
    {
        var result = new TenantUserEditViewModelValidator().Validate(
            new TenantUserEditViewModel
            {
                RoleId = 0,
                HasAccessToAllSpaces = true
            });

        Assert.False(result.IsValid);
        Assert.Single(result.Errors, error =>
            error.Field == nameof(TenantUserEditViewModel.RoleId));
    }

    [Fact]
    public void EditValidator_ShouldRequireAUniqueSpaceWhenGlobalAccessIsDisabled()
    {
        var noSpaceResult = new TenantUserEditViewModelValidator().Validate(
            new TenantUserEditViewModel
            {
                RoleId = 1,
                HasAccessToAllSpaces = false
            });
        var duplicateResult = new TenantUserEditViewModelValidator().Validate(
            new TenantUserEditViewModel
            {
                RoleId = 1,
                HasAccessToAllSpaces = false,
                SpaceIds = [10, 10]
            });

        Assert.Contains(noSpaceResult.Errors, error =>
            error.Field == nameof(TenantUserEditViewModel.SpaceIds));
        Assert.Contains(duplicateResult.Errors, error =>
            error.Field == nameof(TenantUserEditViewModel.SpaceIds));
    }

    [Fact]
    public async Task Service_ShouldGuardSelfEditAndDeactivationBeforeRepositoryAccess()
    {
        var service = CreateService();
        var editException = await Assert.ThrowsAsync<BusinessException>(() =>
            service.GetTenantUserForEditAsync(
                new GetTenantUserForEditInput(
                    1,
                    "current-user",
                    "current-user")));
        var toggleException = await Assert.ThrowsAsync<BusinessException>(() =>
            service.ToggleUserActiveAsync(
                new ToggleTenantUserActiveInput(1, "current-user", "current-user")));

        Assert.Equal("TENANT_USER_SELF_EDIT", editException.Code);
        Assert.Equal("TENANT_USER_SELF_DEACTIVATION", toggleException.Code);
        Assert.IsAssignableFrom<ITransactionalService>(service);
    }

    [Fact]
    public void AdminEditActions_ShouldRequireSystemUserEditPermission()
    {
        var actions = typeof(AdminTenantUserController)
            .GetMethods()
            .Where(method => method.Name == nameof(AdminTenantUserController.Edit))
            .ToList();

        Assert.Equal(2, actions.Count);
        var getAction = Assert.Single(actions, action => action.GetCustomAttributes(typeof(HttpGetAttribute), true).Any());
        var postAction = Assert.Single(actions, action => action.GetCustomAttributes(typeof(HttpPostAttribute), true).Any());

        var getAuthorize = Assert.Single(getAction.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>());
        Assert.Equal(PermissionCatalog.User.Module, getAuthorize.Policy);

        var postAuthorize = Assert.Single(postAction.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>());
        Assert.Equal(PermissionCatalog.User.Edit, postAuthorize.Policy);
    }

    [Fact]
    public void TenantAndAdminEditViews_ShouldUseTheSharedScopeForm()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", ".."));
        var viewsRoot = Directory.Exists(Path.Combine(repoRoot, "src", "KiraTakip.Web", "Views"))
            ? Path.Combine(repoRoot, "src", "KiraTakip.Web", "Views")
            : Path.Combine(repoRoot, "Views");
        var tenantView = File.ReadAllText(Path.Combine(viewsRoot, "TenantUser", "Edit.cshtml"));
        var adminView = File.ReadAllText(Path.Combine(viewsRoot, "AdminTenantUser", "Edit.cshtml"));
        var sharedForm = File.ReadAllText(Path.Combine(viewsRoot, "Shared", "_TenantUserEditFields.cshtml"));
        var uniSharedForm = File.ReadAllText(Path.Combine(viewsRoot, "Shared", "Uni", "_UniTenantScope.cshtml"));

        Assert.True(tenantView.Contains("_TenantUserEditFields", StringComparison.Ordinal) || tenantView.Contains("<uni-tenant-scope", StringComparison.Ordinal));
        Assert.True(adminView.Contains("_TenantUserEditFields", StringComparison.Ordinal) || adminView.Contains("<uni-tenant-scope", StringComparison.Ordinal));
        Assert.Contains("Tüm Alanlara Erişim", sharedForm);
        Assert.Contains("Rezervasyon Alanları", sharedForm);
        Assert.Contains("Tüm Alanlara Erişim", uniSharedForm);
        Assert.Contains("Rezervasyon Alanları", uniSharedForm);
    }

    [Fact]
    public void SuperAdmin_ShouldPassSystemUserEditVisibilityCheck()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "super-1"),
            new Claim(AppClaimTypes.UserType, ((int)KiraTakip.Models.Enums.UserType.Internal).ToString()),
            new Claim("IsSuperAdmin", "true")
        ], "Test"));

        Assert.True(PermissionEvaluator.EvaluatePermission(null, PermissionCatalog.User.Edit, PermissionEvaluator.IsSuperAdmin(user)));
    }

    [Theory]
    [InlineData(typeof(AdminUserController))]
    [InlineData(typeof(AdminTenantUserController))]
    public void ToggleActive_ShouldRequireOwnPermission_UserEditAloneIsRejected(Type controllerType)
    {
        var action = Assert.Single(controllerType.GetMethods(), method => method.Name == "ToggleActive");
        Assert.NotNull(action.GetCustomAttributes(typeof(HttpPostAttribute), true).SingleOrDefault());
        var policy = Assert.Single(action.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>()).Policy!;

        Assert.Equal(PermissionCatalog.User.ToggleActive, policy);

        var editOnly = new HashSet<string>(StringComparer.Ordinal) { PermissionCatalog.User.Module, PermissionCatalog.User.Edit };
        Assert.False(PermissionEvaluator.EvaluatePermission(editOnly, policy, false));

        var withToggle = new HashSet<string>(StringComparer.Ordinal) { PermissionCatalog.User.Module, PermissionCatalog.User.ToggleActive };
        Assert.True(PermissionEvaluator.EvaluatePermission(withToggle, policy, false));
    }

    [Theory]
    [InlineData(typeof(AdminRateController), "AddYear", PermissionCatalog.RateSchedule.AddYear)]
    [InlineData(typeof(TenantUserController), "ToggleStatus", PermissionCatalog.TenantPortal.System.User.ToggleStatus)]
    public void EndpointPermissions_ShouldBeBoundToEndpointNamedPermission(Type controllerType, string actionName, string expectedPermission)
    {
        var action = Assert.Single(controllerType.GetMethods(), method =>
            method.Name == actionName && method.GetCustomAttributes(typeof(HttpPostAttribute), true).Any());
        var policy = Assert.Single(action.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>()).Policy;

        Assert.Equal(expectedPermission, policy);
        Assert.EndsWith(actionName, policy);
        Assert.Contains(policy, controllerType == typeof(TenantUserController) ? PermissionCatalog.TenantAll : PermissionCatalog.InternalAll);
    }

    private static TenantUserService CreateService()
    {
        return new(null!, null!, null!, null!, null!, null!, null!,
                   null!, null!, null!, null!, null!, null!, null!, null!,
                   null!, null!, null!, null!, null!, TestBusinessClock.Create());
    }
}
