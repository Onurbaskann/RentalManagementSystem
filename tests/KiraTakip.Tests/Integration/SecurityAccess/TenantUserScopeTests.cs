using KiraTakip.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.TenantUser;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Tenants;
using KiraTakip.Tests.Integration.Security;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.SecurityAccess;

[Collection("Database collection")]
public sealed class TenantUserScopeTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private const string TargetOutOfScope = "TENANT_USER_TARGET_OUT_OF_SCOPE";
    private const string InvitationOutOfScope = "TENANT_INVITATION_OUT_OF_SCOPE";

    private readonly RecordingInvitationService _invitations = new();

    private sealed record Fixture(
        ScopeMatrix Matrix,
        Tenant Tenant,
        Role Role,
        List<(string Label, PermissionScopeContext Scope, ICurrentUserContext User)> NarrowA1Actors);

    private async Task<Fixture> CreateAsync()
    {
        var matrix = await SeedAsync();
        var tenant = await AccessSeed.AddTenantAsync(Ctx, "M");
        await AccessSeed.AddLeaseAsync(Ctx, tenant, LeaseStatus.Active, matrix.ChildA1);
        await AccessSeed.AddLeaseAsync(Ctx, tenant, LeaseStatus.Active, matrix.ChildA2);
        await AccessSeed.AddLeaseAsync(Ctx, tenant, LeaseStatus.Active, matrix.RootB);
        var role = await AccessSeed.AddRoleAsync(Ctx, RoleScope.Tenant, tenant.Id);
        List<(string, PermissionScopeContext, ICurrentUserContext)> actors =
        [
            ("iç kullanıcı", matrix.ScopeA1(), new AccessUserContext()),
            ("kiracı yöneticisi", TestScopes.ForUser("tenant-manager", matrix.ChildA1.Path),
                new AccessUserContext("tenant-manager", tenant.Id))
        ];
        return new Fixture(matrix, tenant, role, actors);
    }

    private TenantUserService Service(
        PermissionScopeContext scope,
        ICurrentUserContext user,
        ICurrentUserPermissions? permissions = null)
        => AccessServices.TenantUsers(Ctx, scope, user, _invitations, permissions);

    private Task<ApplicationUser> TargetAsync(Fixture f, bool allSpaces, params int[] spaceIds)
        => AccessSeed.AddUserAsync(Ctx, f.Tenant.Id, allSpaces, isActive: false, f.Role, spaceIds);

    private async Task<(bool IsActive, string? Name, bool AllSpaces)> StateAsync(string userId)
    {
        var row = await Ctx.Users.AsNoTracking().Where(user => user.Id == userId)
            .Select(user => new { user.IsActive, user.AdSoyad, user.HasAccessToAllSpaces })
            .SingleAsync();
        return (row.IsActive, row.AdSoyad, row.HasAccessToAllSpaces);
    }

    private async Task<List<int>> ScopeIdsAsync(string userId)
        => (await Ctx.KullaniciYetkiKapsamlari.AsNoTracking()
            .Where(scope => scope.UserId == userId)
            .Select(scope => scope.ScopeId)
            .ToListAsync()).Order().ToList();

    private static EditTenantUserInput Edit(Fixture f, ApplicationUser user, bool allSpaces, params int[] spaceIds)
        => new(f.Tenant.Id, user.Id, "Yeni Ad", f.Role.Id, allSpaces, spaceIds.ToList());

    private static List<int[]> OutOfScopeAssignments(ScopeMatrix matrix) =>
    [
        [matrix.ChildA2.Id],
        [matrix.RootB.Id],
        [matrix.ChildA1.Id, matrix.RootB.Id],
        [matrix.RootA.Id]
    ];

    [Fact]
    public async Task Toggle_NarrowActorTargetOutOfScope_RejectedAndStateUnchanged()
    {
        var f = await CreateAsync();

        foreach (var (_, scope, user) in f.NarrowA1Actors)
        {
            var targets = new List<ApplicationUser> { await TargetAsync(f, true) };
            foreach (var assignment in OutOfScopeAssignments(f.Matrix))
                targets.Add(await TargetAsync(f, false, assignment));

            foreach (var target in targets)
            {
                await ScopeAssert.RejectsAsync(
                    () => Service(scope, user).ToggleUserActiveAsync(
                        new ToggleTenantUserActiveInput(f.Tenant.Id, target.Id)),
                    ErrorType.Forbidden, TargetOutOfScope);
                Assert.False((await StateAsync(target.Id)).IsActive);
            }
        }
    }

    [Fact]
    public async Task Toggle_NarrowActorTargetWithinScope_Works()
    {
        var f = await CreateAsync();

        foreach (var (_, scope, user) in f.NarrowA1Actors)
        {
            var target = await TargetAsync(f, false, f.Matrix.ChildA1.Id);

            await Service(scope, user).ToggleUserActiveAsync(
                new ToggleTenantUserActiveInput(f.Tenant.Id, target.Id));

            Assert.True((await StateAsync(target.Id)).IsActive);
        }
    }

    [Fact]
    public async Task TenantUserOperations_WithoutSessionUser_RejectedAndNothingWritten()
    {
        var f = await CreateAsync();
        var target = await TargetAsync(f, false, f.Matrix.ChildA1.Id);
        var service = Service(f.Matrix.ScopeGlobal(), new AccessUserContext(null));

        await ScopeAssert.RejectsAsync(
            () => service.ToggleUserActiveAsync(new ToggleTenantUserActiveInput(f.Tenant.Id, target.Id)),
            ErrorType.Forbidden, "TENANT_USER_INVALID_ACTOR");
        await ScopeAssert.RejectsAsync(
            () => service.EditTenantUserAsync(Edit(f, target, false, f.Matrix.ChildA1.Id)),
            ErrorType.Forbidden, "TENANT_USER_INVALID_ACTOR");
        await ScopeAssert.RejectsAsync(
            () => service.GetTenantUserForEditAsync(new GetTenantUserForEditInput(f.Tenant.Id, target.Id)),
            ErrorType.Forbidden, "TENANT_USER_INVALID_ACTOR");
        await ScopeAssert.RejectsAsync(
            () => service.SendInvitationAsync(new SendTenantInvitationInput(
                f.Tenant.Id, $"davet-{Guid.NewGuid():N}@test.local", "Davetli", f.Role.Id, [f.Matrix.ChildA1.Id])),
            ErrorType.Forbidden, "TENANT_USER_INVALID_ACTOR");

        var state = await StateAsync(target.Id);
        Assert.False(state.IsActive);
        Assert.NotEqual("Yeni Ad", state.Name);
        Assert.Empty(_invitations.Sent);
    }

    [Fact]
    public async Task Toggle_RootActorWithParentAndChildAssignments_IsWithinScope()
    {
        var f = await CreateAsync();
        var target = await TargetAsync(f, false, f.Matrix.RootA.Id, f.Matrix.ChildA1.Id, f.Matrix.ChildA2.Id);

        await Service(f.Matrix.ScopeA(), new AccessUserContext()).ToggleUserActiveAsync(
            new ToggleTenantUserActiveInput(f.Tenant.Id, target.Id));

        Assert.True((await StateAsync(target.Id)).IsActive);
    }

    [Fact]
    public async Task GetTenantUserForEdit_NarrowActorTargetOutOfScope_RejectedAndWithinWorks()
    {
        var f = await CreateAsync();
        var inside = await TargetAsync(f, false, f.Matrix.ChildA1.Id);

        foreach (var (_, scope, user) in f.NarrowA1Actors)
        {
            foreach (var assignment in OutOfScopeAssignments(f.Matrix))
            {
                var target = await TargetAsync(f, false, assignment);
                await ScopeAssert.RejectsAsync(
                    () => Service(scope, user).GetTenantUserForEditAsync(
                        new GetTenantUserForEditInput(f.Tenant.Id, target.Id)),
                    ErrorType.Forbidden, TargetOutOfScope);
            }

            var allSpaces = await TargetAsync(f, true);
            await ScopeAssert.RejectsAsync(
                () => Service(scope, user).GetTenantUserForEditAsync(
                    new GetTenantUserForEditInput(f.Tenant.Id, allSpaces.Id)),
                ErrorType.Forbidden, TargetOutOfScope);

            var data = await Service(scope, user).GetTenantUserForEditAsync(
                new GetTenantUserForEditInput(f.Tenant.Id, inside.Id));
            Assert.Equal(inside.Id, data.Id);
        }
    }

    [Fact]
    public async Task Edit_NarrowActorTargetOutOfScope_RejectedAndNothingChanges()
    {
        var f = await CreateAsync();

        foreach (var (_, scope, user) in f.NarrowA1Actors)
        {
            var targets = new List<(ApplicationUser User, int[] Assignment)> { (await TargetAsync(f, true), []) };
            foreach (var assignment in OutOfScopeAssignments(f.Matrix))
                targets.Add((await TargetAsync(f, false, assignment), assignment));

            foreach (var (target, assignment) in targets)
            {
                await ScopeAssert.RejectsAsync(
                    () => Service(scope, user).EditTenantUserAsync(Edit(f, target, false, f.Matrix.ChildA1.Id)),
                    ErrorType.Forbidden, TargetOutOfScope);

                var state = await StateAsync(target.Id);
                Assert.NotEqual("Yeni Ad", state.Name);
                Assert.Equal(assignment.Length == 0, state.AllSpaces);
                Assert.Equal(assignment.Order().ToList(), await ScopeIdsAsync(target.Id));
            }
        }
    }

    [Fact]
    public async Task Edit_NarrowActorTargetWithinScope_UpdatesAndForgedAllSpacesPostIsRejected()
    {
        var f = await CreateAsync();

        foreach (var (_, scope, user) in f.NarrowA1Actors)
        {
            var target = await TargetAsync(f, false, f.Matrix.ChildA1.Id);

            await ScopeAssert.RejectsAsync(
                () => Service(scope, user).EditTenantUserAsync(Edit(f, target, true)),
                ErrorType.Forbidden, "TENANT_USER_ALL_SPACES_FORBIDDEN");
            Assert.False((await StateAsync(target.Id)).AllSpaces);

            await Service(scope, user).EditTenantUserAsync(Edit(f, target, false, f.Matrix.ChildA1.Id));
            Assert.Equal("Yeni Ad", (await StateAsync(target.Id)).Name);
            Assert.Equal([f.Matrix.ChildA1.Id], await ScopeIdsAsync(target.Id));
        }
    }

    [Fact]
    public async Task Edit_NarrowActorNewAssignmentOutsideScopeOrEmpty_RejectedAndScopeUnchanged()
    {
        var f = await CreateAsync();
        var target = await TargetAsync(f, false, f.Matrix.ChildA1.Id);
        var service = Service(f.Matrix.ScopeA1(), new AccessUserContext());
        var invalid = new int[][]
        {
            [f.Matrix.ChildA2.Id],
            [f.Matrix.ChildA1.Id, f.Matrix.RootB.Id],
            []
        };

        foreach (var selection in invalid)
        {
            await ScopeAssert.RejectsAsync(
                () => service.EditTenantUserAsync(Edit(f, target, false, selection)),
                ErrorType.Failure, "TENANT_USER_INVALID_SPACE_SCOPE");
        }

        Assert.Equal([f.Matrix.ChildA1.Id], await ScopeIdsAsync(target.Id));
        Assert.NotEqual("Yeni Ad", (await StateAsync(target.Id)).Name);
    }

    [Fact]
    public async Task Edit_NarrowActor_PreservesAssignmentWhosePathCannotBeResolved()
    {
        var f = await CreateAsync();
        var inactive = await AccessSeed.AddInactiveChildAsync(Ctx, f.Matrix.ChildA1);
        var target = await TargetAsync(f, false, f.Matrix.ChildA1.Id, inactive.Id);

        await Service(f.Matrix.ScopeA1(), new AccessUserContext())
            .EditTenantUserAsync(Edit(f, target, false, f.Matrix.ChildA1.Id));

        Assert.Equal(new[] { f.Matrix.ChildA1.Id, inactive.Id }.Order().ToList(), await ScopeIdsAsync(target.Id));
        Assert.Equal("Yeni Ad", (await StateAsync(target.Id)).Name);
    }

    [Fact]
    public async Task InvitationCancelAndResend_NarrowActorInvitationOutOfScope_RejectedAndInvitationUntouched()
    {
        var f = await CreateAsync();

        foreach (var (_, scope, user) in f.NarrowA1Actors)
        {
            var invitations = new List<Invitation>
            {
                await AccessSeed.AddInvitationAsync(Ctx, f.Matrix.UserId, f.Role, f.Tenant.Id, true)
            };
            foreach (var assignment in OutOfScopeAssignments(f.Matrix))
                invitations.Add(await AccessSeed.AddInvitationAsync(
                    Ctx, f.Matrix.UserId, f.Role, f.Tenant.Id, false, assignment));

            foreach (var invitation in invitations)
            {
                await ScopeAssert.RejectsAsync(
                    () => Service(scope, user).CancelInvitationAsync(
                        new CancelTenantInvitationInput(f.Tenant.Id, invitation.Id)),
                    ErrorType.Forbidden, InvitationOutOfScope);
                await ScopeAssert.RejectsAsync(
                    () => Service(scope, user).ResendInvitationAsync(
                        new ResendTenantInvitationInput(f.Tenant.Id, invitation.Id)),
                    ErrorType.Forbidden, InvitationOutOfScope);
            }

            var ids = invitations.Select(invitation => invitation.Id).ToList();
            var statuses = await Ctx.Davetiyeler.IgnoreQueryFilters().AsNoTracking()
                .Where(invitation => ids.Contains(invitation.Id))
                .Select(invitation => invitation.Status)
                .ToListAsync();
            Assert.All(statuses, status => Assert.Equal(InvitationStatus.Pending, status));
        }

        Assert.Empty(_invitations.Cancelled);
        Assert.Empty(_invitations.Resent);
    }

    [Fact]
    public async Task InvitationCancelAndResend_NarrowActorInvitationWithinScope_ReachesInvitationService()
    {
        var f = await CreateAsync();
        var inside = await AccessSeed.AddInvitationAsync(Ctx, f.Matrix.UserId, f.Role, f.Tenant.Id, false, f.Matrix.ChildA1.Id);
        var (_, scope, user) = f.NarrowA1Actors[0];

        await Service(scope, user).CancelInvitationAsync(new CancelTenantInvitationInput(f.Tenant.Id, inside.Id));
        await Service(scope, user).ResendInvitationAsync(
            new ResendTenantInvitationInput(f.Tenant.Id, inside.Id));

        Assert.Equal([inside.Id], _invitations.Cancelled);
        Assert.Equal([inside.Id], _invitations.Resent);
    }

    [Fact]
    public async Task GlobalActorAndAllSpacesTenantManager_AreNotRestrictedByTargetScope()
    {
        var f = await CreateAsync();
        var actors = new (PermissionScopeContext Scope, ICurrentUserContext User)[]
        {
            (f.Matrix.ScopeGlobal(), new AccessUserContext()),
            (TestScopes.Global("tenant-manager"), new AccessUserContext("tenant-manager", f.Tenant.Id))
        };

        foreach (var (scope, user) in actors)
        {
            var wide = await TargetAsync(f, true);
            var outside = await TargetAsync(f, false, f.Matrix.RootB.Id);
            var invitation = await AccessSeed.AddInvitationAsync(Ctx, f.Matrix.UserId, f.Role, f.Tenant.Id, true);

            await Service(scope, user).ToggleUserActiveAsync(new ToggleTenantUserActiveInput(f.Tenant.Id, wide.Id));
            await Service(scope, user).EditTenantUserAsync(Edit(f, outside, false, f.Matrix.RootB.Id));
            var data = await Service(scope, user).GetTenantUserForEditAsync(
                new GetTenantUserForEditInput(f.Tenant.Id, wide.Id));
            await Service(scope, user).ResendInvitationAsync(
                new ResendTenantInvitationInput(f.Tenant.Id, invitation.Id));

            Assert.True((await StateAsync(wide.Id)).IsActive);
            Assert.Equal("Yeni Ad", (await StateAsync(outside.Id)).Name);
            Assert.True(data.HasAccessToAllSpaces);
            Assert.Contains(invitation.Id, _invitations.Resent);
        }
    }

    [Fact]
    public async Task SendInvitation_NarrowActor_AllSpacesAndOutOfScopeSpaceRejectedInScopeAccepted()
    {
        var f = await CreateAsync();
        var (_, scope, user) = f.NarrowA1Actors[0];
        SendTenantInvitationInput Input(List<int>? spaceIds)
            => new(f.Tenant.Id, $"davet-{Guid.NewGuid():N}@test.local", "Davetli", f.Role.Id, spaceIds);

        await ScopeAssert.RejectsAsync(
            () => Service(scope, user).SendInvitationAsync(Input(null)),
            ErrorType.Failure, "TENANT_INVITATION_ALL_SPACES_FORBIDDEN");
        await ScopeAssert.RejectsAsync(
            () => Service(scope, user).SendInvitationAsync(Input([f.Matrix.ChildA2.Id])),
            ErrorType.Failure, "TENANT_INVITATION_INVALID_SPACE");
        await ScopeAssert.RejectsAsync(
            () => Service(scope, user).SendInvitationAsync(Input([f.Matrix.ChildA1.Id, f.Matrix.RootB.Id])),
            ErrorType.Failure, "TENANT_INVITATION_INVALID_SPACE");
        Assert.Empty(_invitations.Sent);

        await Service(scope, user).SendInvitationAsync(Input([f.Matrix.ChildA1.Id]));

        Assert.Equal([f.Matrix.ChildA1.Id], _invitations.Sent.Single().SpaceIds);
    }

    [Fact]
    public async Task InitialRepresentativeInvitation_NarrowActorForbiddenGlobalActorSendsAllSpaces()
    {
        var f = await CreateAsync();
        var managerRole = await Ctx.Roller.AsNoTracking().FirstOrDefaultAsync(role =>
            role.TenantId == null && role.Name == RoleNames.KiraciYoneticisi && role.IsActive);
        if (managerRole == null)
        {
            Ctx.Roller.Add(new Role
            {
                Name = RoleNames.KiraciYoneticisi,
                Scope = RoleScope.Tenant,
                IsSystemRole = true,
                IsActive = true
            });
            await Ctx.SaveChangesAsync();
        }

        var input = new SendInitialTenantRepresentativeInput(
            f.Tenant.Id, $"ilk-{Guid.NewGuid():N}@test.local", "İlk Temsilci");
        var permitted = new TestCurrentUserPermissions(PermissionCatalog.Tenant.InviteInitialRepresentative);

        foreach (var (_, scope, user) in f.NarrowA1Actors)
        {
            await ScopeAssert.RejectsAsync(
                () => Service(scope, user, permitted).TrySendInitialRepresentativeInvitationAsync(input),
                ErrorType.Forbidden, "TENANT_INITIAL_INVITATION_REQUIRES_GLOBAL_ACCESS");
        }
        Assert.Empty(_invitations.Sent);

        await ScopeAssert.RejectsAsync(
            () => Service(f.Matrix.ScopeGlobal(), new AccessUserContext())
                .TrySendInitialRepresentativeInvitationAsync(input),
            ErrorType.Forbidden, "TENANT_INITIAL_INVITATION_NOT_PERMITTED");
        Assert.Empty(_invitations.Sent);

        var result = await Service(f.Matrix.ScopeGlobal(), new AccessUserContext(), permitted)
            .TrySendInitialRepresentativeInvitationAsync(input);

        Assert.True(result.Sent);
        var sent = _invitations.Sent.Single();
        Assert.True(sent.HasAccessToAllSpaces);
        Assert.Equal(f.Tenant.Id, sent.TenantId);
    }
}
