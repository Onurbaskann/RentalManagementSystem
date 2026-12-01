using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.TenantUser;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Tenants;
using KiraTakip.Tests.Integration.Security;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.SecurityAccess;

[Collection("Database collection")]
public sealed class TenantVisibilityTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private const string TenantOutOfScope = "TENANT_USER_TENANT_OUT_OF_SCOPE";

    private readonly RecordingInvitationService _invitations = new();

    private TenantService Tenants(PermissionScopeContext scope)
        => new(new TenantRepository(Ctx, TestBusinessClock.Create()), null!, null!, null!, null!, scope, null!, TestBusinessClock.Create());

    private TenantUserService TenantUsers(PermissionScopeContext scope)
        => AccessServices.TenantUsers(Ctx, scope, new AccessUserContext(), _invitations);

    private Task<bool> InScopeAsync(int tenantId, PermissionScopeContext scope)
        => new TenantRepository(Ctx, TestBusinessClock.Create()).IsInScopeAsync(tenantId, scope.SpaceScope);

    [Theory]
    [InlineData(LeaseStatus.Terminated)]
    [InlineData(LeaseStatus.Ended)]
    public async Task Visibility_TenantWithClosedLeaseInScope_VisibleToNarrowUserOnly(LeaseStatus closedStatus)
    {
        var matrix = await SeedAsync();
        var tenant = await AccessSeed.AddTenantAsync(Ctx, "K");
        await AccessSeed.AddLeaseAsync(Ctx, tenant, closedStatus, matrix.ChildA1);

        Assert.True(await InScopeAsync(tenant.Id, matrix.ScopeA1()));
        Assert.True(await InScopeAsync(tenant.Id, matrix.ScopeA()));
        Assert.True(await InScopeAsync(tenant.Id, matrix.ScopeGlobal()));
        Assert.False(await InScopeAsync(tenant.Id, matrix.ScopeB()));
        Assert.False(await InScopeAsync(tenant.Id, matrix.ScopeNone()));
        Assert.Contains(tenant.Id, (await Tenants(matrix.ScopeA1()).GetAllAsync()).Select(item => item.Id));
        Assert.DoesNotContain(tenant.Id, (await Tenants(matrix.ScopeB()).GetAllAsync()).Select(item => item.Id));
    }

    [Fact]
    public async Task Visibility_ReservationOnlyAndLeaselessTenants_HiddenFromNarrowUserVisibleToGlobal()
    {
        var matrix = await SeedAsync();
        var reservationOnly = await AccessSeed.AddTenantAsync(Ctx, "R");
        await AccessSeed.AddReservationAsync(Ctx, matrix, reservationOnly, matrix.ChildA1);
        var leaseless = await AccessSeed.AddTenantAsync(Ctx, "L");

        foreach (var scope in new[] { matrix.ScopeA1(), matrix.ScopeA(), matrix.ScopeNone() })
        {
            Assert.False(await InScopeAsync(reservationOnly.Id, scope));
            Assert.False(await InScopeAsync(leaseless.Id, scope));
            var visible = (await Tenants(scope).GetAllAsync()).Select(item => item.Id).ToList();
            Assert.DoesNotContain(reservationOnly.Id, visible);
            Assert.DoesNotContain(leaseless.Id, visible);
        }

        Assert.True(await InScopeAsync(reservationOnly.Id, matrix.ScopeGlobal()));
        Assert.True(await InScopeAsync(leaseless.Id, matrix.ScopeGlobal()));
        var globalVisible = (await Tenants(matrix.ScopeGlobal()).GetAllAsync()).Select(item => item.Id).ToList();
        Assert.Contains(reservationOnly.Id, globalVisible);
        Assert.Contains(leaseless.Id, globalVisible);
    }

    [Fact]
    public async Task TenantUserManagement_ReservationOnlyTenant_ClosedToNarrowUserAndStateUnchanged()
    {
        var matrix = await SeedAsync();
        var tenant = await AccessSeed.AddTenantAsync(Ctx, "R");
        await AccessSeed.AddReservationAsync(Ctx, matrix, tenant, matrix.ChildA1);
        var role = await AccessSeed.AddRoleAsync(Ctx, RoleScope.Tenant, tenant.Id);
        var user = await AccessSeed.AddUserAsync(Ctx, tenant.Id, false, isActive: false, role, matrix.ChildA1.Id);
        var invitation = await AccessSeed.AddInvitationAsync(Ctx, matrix.UserId, role, tenant.Id, false, matrix.ChildA1.Id);
        var service = TenantUsers(matrix.ScopeA1());

        await ScopeAssert.RejectsAsync(
            () => service.GetTenantUsersPageAsync(new GetTenantUsersPageInput(tenant.Id, new TableQuery { Size = 10 })),
            ErrorType.Forbidden, TenantOutOfScope);
        await ScopeAssert.RejectsAsync(
            () => service.ToggleUserActiveAsync(new ToggleTenantUserActiveInput(tenant.Id, user.Id, "access-actor")),
            ErrorType.Forbidden, TenantOutOfScope);
        await ScopeAssert.RejectsAsync(
            () => service.GetTenantUserForEditAsync(new GetTenantUserForEditInput(tenant.Id, user.Id, "access-actor")),
            ErrorType.Forbidden, TenantOutOfScope);
        await ScopeAssert.RejectsAsync(
            () => service.EditTenantUserAsync(new EditTenantUserInput(
                tenant.Id, user.Id, "Yeni Ad", role.Id, false, [matrix.ChildA1.Id], "access-actor")),
            ErrorType.Forbidden, TenantOutOfScope);
        await ScopeAssert.RejectsAsync(
            () => service.CancelInvitationAsync(new CancelTenantInvitationInput(tenant.Id, invitation.Id)),
            ErrorType.Forbidden, TenantOutOfScope);
        await ScopeAssert.RejectsAsync(
            () => service.ResendInvitationAsync(new ResendTenantInvitationInput(tenant.Id, invitation.Id, "access-actor")),
            ErrorType.Forbidden, TenantOutOfScope);
        await ScopeAssert.RejectsAsync(
            () => service.GetInviteDataAsync(new GetInviteDataInput(tenant.Id, "access-actor")),
            ErrorType.Forbidden, TenantOutOfScope);
        await ScopeAssert.RejectsAsync(
            () => service.SendInvitationAsync(new SendTenantInvitationInput(
                tenant.Id, $"davet-{Guid.NewGuid():N}@test.local", "Davetli", role.Id, "access-actor", [matrix.ChildA1.Id])),
            ErrorType.Forbidden, TenantOutOfScope);

        var stored = await Ctx.Users.AsNoTracking().Where(item => item.Id == user.Id)
            .Select(item => new { item.IsActive, item.AdSoyad }).SingleAsync();
        Assert.False(stored.IsActive);
        Assert.NotEqual("Yeni Ad", stored.AdSoyad);
        Assert.Equal(InvitationStatus.Pending, await Ctx.Davetiyeler.IgnoreQueryFilters().AsNoTracking()
            .Where(item => item.Id == invitation.Id).Select(item => item.Status).SingleAsync());
        Assert.Empty(_invitations.Cancelled);
        Assert.Empty(_invitations.Resent);
        Assert.Empty(_invitations.Sent);
    }

    [Fact]
    public async Task TenantUserManagement_ReservationOnlyTenant_OpenToGlobalUser()
    {
        var matrix = await SeedAsync();
        var tenant = await AccessSeed.AddTenantAsync(Ctx, "R");
        await AccessSeed.AddReservationAsync(Ctx, matrix, tenant, matrix.ChildA1);

        var page = await TenantUsers(matrix.ScopeGlobal())
            .GetTenantUsersPageAsync(new GetTenantUsersPageInput(tenant.Id, new TableQuery { Size = 10 }));

        Assert.Equal(tenant.DisplayName, page.TenantDisplayName);
    }

    [Fact]
    public async Task TenantUserManagement_ClosedLeaseTenant_OpenToNarrowUserInScopeAndClosedOutsideScope()
    {
        var matrix = await SeedAsync();
        var tenant = await AccessSeed.AddTenantAsync(Ctx, "K");
        await AccessSeed.AddLeaseAsync(Ctx, tenant, LeaseStatus.Terminated, matrix.ChildA1);
        var query = new GetTenantUsersPageInput(tenant.Id, new TableQuery { Size = 10 });

        var page = await TenantUsers(matrix.ScopeA1()).GetTenantUsersPageAsync(query);

        Assert.Equal(tenant.DisplayName, page.TenantDisplayName);
        await ScopeAssert.RejectsAsync(
            () => TenantUsers(matrix.ScopeB()).GetTenantUsersPageAsync(query), ErrorType.Forbidden, TenantOutOfScope);
    }
}
