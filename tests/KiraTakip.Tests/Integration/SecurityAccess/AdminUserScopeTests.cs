using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.AdminUser;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Identity;
using KiraTakip.Tests.Integration.Security;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.SecurityAccess;

[Collection("Database collection")]
public sealed class AdminUserScopeTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private const string TargetOutOfScope = "ADMIN_USER_TARGET_OUT_OF_SCOPE";
    private const string InvitationOutOfScope = "ADMIN_USER_INVITATION_OUT_OF_SCOPE";
    private const string AllSpacesForbidden = "ADMIN_USER_ALL_SPACES_FORBIDDEN";
    private const string InvalidActor = "AdminUser.InvalidActor";
    private const string SelectedSpaceIds = "SelectedSpaceIds";

    private readonly RecordingInvitationService _invitations = new();

    private AdminUserService Service(PermissionScopeContext scope) => AccessServices.Admin(Ctx, scope, _invitations);

    private Task<Role> InternalRoleAsync() => AccessSeed.AddRoleAsync(Ctx, RoleScope.Internal, null);

    private Task<ApplicationUser> TargetAsync(Role role, bool allSpaces, params int[] spaceIds)
        => AccessSeed.AddUserAsync(Ctx, null, allSpaces, isActive: true, role, spaceIds);

    private async Task<List<int>> ScopeIdsAsync(string userId)
        => (await Ctx.KullaniciYetkiKapsamlari.AsNoTracking()
            .Where(scope => scope.UserId == userId)
            .Select(scope => scope.ScopeId)
            .ToListAsync()).Order().ToList();

    private async Task<(bool IsActive, string? Name, bool AllSpaces)> StateAsync(string userId)
    {
        var row = await Ctx.Users.AsNoTracking().Where(user => user.Id == userId)
            .Select(user => new { user.IsActive, user.AdSoyad, user.HasAccessToAllSpaces })
            .SingleAsync();
        return (row.IsActive, row.AdSoyad, row.HasAccessToAllSpaces);
    }

    private static UpdateAdminUserInput Update(ApplicationUser user, Role role, bool allSpaces, params int[] spaceIds)
        => new(user.Id, "Yeni Ad", role.Id, allSpaces, spaceIds);

    [Fact]
    public async Task ToggleActive_TargetSemanticallyWithinActor_ParentChildCombinationsSucceed()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var service = Service(matrix.ScopeA());
        var assignments = new[]
        {
            new[] { matrix.RootA.Id },
            new[] { matrix.RootA.Id, matrix.ChildA1.Id, matrix.ChildA2.Id },
            new[] { matrix.ChildA1.Id, matrix.ChildA2.Id },
            new[] { matrix.ChildA2.Id }
        };

        foreach (var spaceIds in assignments)
        {
            var target = await TargetAsync(role, false, spaceIds);

            await service.ToggleActiveAsync(new ToggleAdminUserActiveInput(target.Id));

            Assert.False((await StateAsync(target.Id)).IsActive);
        }
    }

    [Fact]
    public async Task AdminActions_WithoutSessionUser_RejectedAndNothingWritten()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var target = await TargetAsync(role, false, matrix.ChildA1.Id);
        var service = AccessServices.Admin(Ctx, matrix.ScopeGlobal(), _invitations, new AccessUserContext(null));

        await ScopeAssert.RejectsAsync(
            () => service.ToggleActiveAsync(new ToggleAdminUserActiveInput(target.Id)),
            ErrorType.Forbidden, InvalidActor);
        await ScopeAssert.RejectsAsync(
            () => service.UpdateAsync(Update(target, role, false, matrix.ChildA1.Id)),
            ErrorType.Forbidden, InvalidActor);
        await ScopeAssert.RejectsAsync(
            () => service.GetEditDataAsync(new GetAdminUserEditDataInput(target.Id)),
            ErrorType.Forbidden, InvalidActor);
        await ScopeAssert.RejectsAsync(
            () => service.SendInvitationAsync(new SendAdminUserInvitationInput(
                $"davet-{Guid.NewGuid():N}@test.local", "Davetli", role.Id, true, [])),
            ErrorType.Forbidden, InvalidActor);
        Assert.Empty(_invitations.Sent);

        var state = await StateAsync(target.Id);
        Assert.True(state.IsActive);
        Assert.NotEqual("Yeni Ad", state.Name);
    }

    [Fact]
    public async Task ToggleActive_SessionUserIsTarget_RejectedAndOtherUserStillAllowed()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var self = await TargetAsync(role, false, matrix.ChildA1.Id);
        var other = await TargetAsync(role, false, matrix.ChildA1.Id);
        var service = AccessServices.Admin(Ctx, matrix.ScopeGlobal(), _invitations, new AccessUserContext(self.Id));

        var exception = await Assert.ThrowsAsync<BusinessException>(
            () => service.ToggleActiveAsync(new ToggleAdminUserActiveInput(self.Id)));
        Assert.Equal(ErrorType.Forbidden, exception.ErrorType);
        Assert.True((await StateAsync(self.Id)).IsActive);

        await service.ToggleActiveAsync(new ToggleAdminUserActiveInput(other.Id));
        Assert.False((await StateAsync(other.Id)).IsActive);

        var data = await service.GetEditDataAsync(new GetAdminUserEditDataInput(self.Id));
        Assert.True(data!.IsCurrentUser);
    }

    [Fact]
    public async Task ToggleActive_TargetWiderOrOutsideActor_RejectedAndStateUnchanged()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var cases = new (PermissionScopeContext Actor, bool AllSpaces, int[] Spaces)[]
        {
            (matrix.ScopeA1(), false, [matrix.RootA.Id]),
            (matrix.ScopeA1(), false, [matrix.ChildA1.Id, matrix.ChildA2.Id]),
            (matrix.ScopeA1(), false, [matrix.ChildA1.Id, matrix.RootB.Id]),
            (matrix.ScopeA(), false, [matrix.ChildA1.Id, matrix.RootB.Id]),
            (matrix.ScopeA1(), true, []),
            (matrix.ScopeA(), true, []),
            (matrix.ScopeNumericPrefix(), false, [matrix.PrefixRoot.Id])
        };

        foreach (var (actor, allSpaces, spaces) in cases)
        {
            var target = await TargetAsync(role, allSpaces, spaces);

            await ScopeAssert.RejectsAsync(
                () => Service(actor).ToggleActiveAsync(new ToggleAdminUserActiveInput(target.Id)),
                ErrorType.Forbidden, TargetOutOfScope);

            Assert.True((await StateAsync(target.Id)).IsActive);
        }
    }

    [Fact]
    public async Task GetEditData_TargetWiderThanActor_RejectedAndGlobalActorSucceeds()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var wide = await TargetAsync(role, false, matrix.RootA.Id);
        var global = await TargetAsync(role, true);

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeA1()).GetEditDataAsync(new GetAdminUserEditDataInput(wide.Id)),
            ErrorType.Forbidden, TargetOutOfScope);
        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeA()).GetEditDataAsync(new GetAdminUserEditDataInput(global.Id)),
            ErrorType.Forbidden, TargetOutOfScope);

        var data = await Service(matrix.ScopeGlobal())
            .GetEditDataAsync(new GetAdminUserEditDataInput(global.Id));
        Assert.NotNull(data);
        Assert.True(data.HasAccessToAllSpaces);
    }

    [Fact]
    public async Task Update_TargetWiderOrGlobal_RejectedAndNothingChanges()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var wide = await TargetAsync(role, false, matrix.RootA.Id);
        var global = await TargetAsync(role, true);
        var service = Service(matrix.ScopeA1());

        await ScopeAssert.RejectsAsync(
            () => service.UpdateAsync(Update(wide, role, false, matrix.ChildA1.Id)), ErrorType.Forbidden, TargetOutOfScope);
        await ScopeAssert.RejectsAsync(
            () => service.UpdateAsync(Update(global, role, false, matrix.ChildA1.Id)), ErrorType.Forbidden, TargetOutOfScope);

        Assert.Equal([matrix.RootA.Id], await ScopeIdsAsync(wide.Id));
        Assert.Empty(await ScopeIdsAsync(global.Id));
        Assert.NotEqual("Yeni Ad", (await StateAsync(wide.Id)).Name);
        Assert.True((await StateAsync(global.Id)).AllSpaces);
    }

    [Fact]
    public async Task Update_NarrowActorForgedAllSpacesPost_RejectedAndScopeUnchanged()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var target = await TargetAsync(role, false, matrix.ChildA1.Id);

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeA1()).UpdateAsync(Update(target, role, true)),
            ErrorType.Forbidden, AllSpacesForbidden);

        var state = await StateAsync(target.Id);
        Assert.False(state.AllSpaces);
        Assert.Equal([matrix.ChildA1.Id], await ScopeIdsAsync(target.Id));
    }

    [Fact]
    public async Task Update_NarrowActorNewAssignmentOutsideScope_RejectedAndScopeUnchanged()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var target = await TargetAsync(role, false, matrix.ChildA1.Id);
        var service = Service(matrix.ScopeA1());
        var invalidSelections = new[]
        {
            new[] { matrix.ChildA1.Id, matrix.RootB.Id },
            new[] { matrix.RootA.Id },
            new[] { matrix.ChildA2.Id },
            new[] { matrix.PrefixRoot.Id },
            new[] { int.MaxValue }
        };

        foreach (var selection in invalidSelections)
        {
            var exception = await Assert.ThrowsAsync<BusinessValidationException>(
                () => service.UpdateAsync(Update(target, role, false, selection)));
            Assert.Equal(SelectedSpaceIds, exception.Field);
        }

        Assert.Equal([matrix.ChildA1.Id], await ScopeIdsAsync(target.Id));
        Assert.NotEqual("Yeni Ad", (await StateAsync(target.Id)).Name);
    }

    [Fact]
    public async Task Update_NarrowActorEmptySelection_RejectedAndScopeUnchanged()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var target = await TargetAsync(role, false, matrix.ChildA1.Id);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => Service(matrix.ScopeA1()).UpdateAsync(Update(target, role, false)));

        Assert.Equal(SelectedSpaceIds, exception.Field);
        Assert.Equal([matrix.ChildA1.Id], await ScopeIdsAsync(target.Id));
    }

    [Fact]
    public async Task Update_NarrowActorAuthorizedChild_IsSelectableButAncestorIsNot()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var target = await TargetAsync(role, false, matrix.ChildA1.Id);

        await Service(matrix.ScopeA()).UpdateAsync(Update(target, role, false, matrix.ChildA2.Id));
        Assert.Equal([matrix.ChildA2.Id], await ScopeIdsAsync(target.Id));

        var narrowTarget = await TargetAsync(role, false, matrix.ChildA1.Id);
        await Assert.ThrowsAsync<BusinessValidationException>(
            () => Service(matrix.ScopeA1()).UpdateAsync(Update(narrowTarget, role, false, matrix.RootA.Id)));
        Assert.Equal([matrix.ChildA1.Id], await ScopeIdsAsync(narrowTarget.Id));
    }

    [Fact]
    public async Task Update_GlobalActor_AllowsAllSpacesAndEmptySelection()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var target = await TargetAsync(role, false, matrix.ChildA1.Id, matrix.RootB.Id);
        var service = Service(matrix.ScopeGlobal());

        await service.UpdateAsync(Update(target, role, true));
        Assert.True((await StateAsync(target.Id)).AllSpaces);
        Assert.Empty(await ScopeIdsAsync(target.Id));

        await service.UpdateAsync(Update(target, role, false));
        Assert.False((await StateAsync(target.Id)).AllSpaces);
        Assert.Empty(await ScopeIdsAsync(target.Id));
    }

    [Fact]
    public async Task Update_NarrowActor_PreservesAssignmentWhosePathCannotBeResolved()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var inactive = await AccessSeed.AddInactiveChildAsync(Ctx, matrix.ChildA1);
        var target = await TargetAsync(role, false, matrix.ChildA1.Id, inactive.Id);

        await Service(matrix.ScopeA1()).UpdateAsync(Update(target, role, false, matrix.ChildA1.Id));

        Assert.Equal(new[] { matrix.ChildA1.Id, inactive.Id }.Order().ToList(), await ScopeIdsAsync(target.Id));
        Assert.Equal("Yeni Ad", (await StateAsync(target.Id)).Name);
    }

    [Fact]
    public async Task Update_NarrowActor_PreservesOutOfScopeAssignmentOfSoftDeletedSpace()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var deleted = await SpaceTestSeed.AddChildAsync(Ctx, matrix.RootB, "Silinmiş Alan");
        await Ctx.Spaces.IgnoreQueryFilters().Where(space => space.Id == deleted.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(space => space.IsDeleted, true));
        var target = await TargetAsync(role, false, matrix.ChildA1.Id, deleted.Id);

        await Service(matrix.ScopeA1()).UpdateAsync(Update(target, role, false, matrix.ChildA1.Id));

        Assert.Equal(new[] { matrix.ChildA1.Id, deleted.Id }.Order().ToList(), await ScopeIdsAsync(target.Id));
        Assert.Equal("Yeni Ad", (await StateAsync(target.Id)).Name);
    }

    [Fact]
    public async Task InvitationCancelAndResend_InvitationWiderThanActor_RejectedAndInvitationUntouched()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var service = Service(matrix.ScopeA1());
        var invitations = new[]
        {
            await AccessSeed.AddInvitationAsync(Ctx, matrix.UserId, role, null, true),
            await AccessSeed.AddInvitationAsync(Ctx, matrix.UserId, role, null, false, matrix.RootA.Id),
            await AccessSeed.AddInvitationAsync(Ctx, matrix.UserId, role, null, false, matrix.ChildA1.Id, matrix.RootB.Id),
            await AccessSeed.AddInvitationAsync(Ctx, matrix.UserId, role, null, false, matrix.ChildA2.Id)
        };

        foreach (var invitation in invitations)
        {
            await ScopeAssert.RejectsAsync(
                () => service.CancelInvitationAsync(new CancelAdminUserInvitationInput(invitation.Id)),
                ErrorType.Forbidden, InvitationOutOfScope);
            await ScopeAssert.RejectsAsync(
                () => service.ResendInvitationAsync(new ResendAdminUserInvitationInput(invitation.Id)),
                ErrorType.Forbidden, InvitationOutOfScope);
        }

        Assert.Empty(_invitations.Cancelled);
        Assert.Empty(_invitations.Resent);
        var ids = invitations.Select(invitation => invitation.Id).ToList();
        var statuses = await Ctx.Davetiyeler.IgnoreQueryFilters().AsNoTracking()
            .Where(invitation => ids.Contains(invitation.Id))
            .Select(invitation => invitation.Status)
            .ToListAsync();
        Assert.All(statuses, status => Assert.Equal(InvitationStatus.Pending, status));
    }

    [Fact]
    public async Task InvitationCancelAndResend_InvitationWithinActor_ReachesInvitationService()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var inside = await AccessSeed.AddInvitationAsync(Ctx, matrix.UserId, role, null, false, matrix.ChildA1.Id);
        var service = Service(matrix.ScopeA());

        await service.CancelInvitationAsync(new CancelAdminUserInvitationInput(inside.Id));
        await service.ResendInvitationAsync(new ResendAdminUserInvitationInput(inside.Id));

        Assert.Equal([inside.Id], _invitations.Cancelled);
        Assert.Equal([inside.Id], _invitations.Resent);
    }

    [Fact]
    public async Task InvitationCancelAndResend_GlobalActor_CanManageAllSpacesInvitation()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var invitation = await AccessSeed.AddInvitationAsync(Ctx, matrix.UserId, role, null, true);

        await Service(matrix.ScopeGlobal()).CancelInvitationAsync(new CancelAdminUserInvitationInput(invitation.Id));

        Assert.Equal([invitation.Id], _invitations.Cancelled);
    }

    [Fact]
    public async Task SendInvitation_NarrowActor_AllSpacesEmptyOrOutOfScopeSelectionRejected()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var service = Service(matrix.ScopeA1());
        SendAdminUserInvitationInput Input(bool allSpaces, params int[] spaceIds)
            => new($"davet-{Guid.NewGuid():N}@test.local", "Davetli", role.Id, allSpaces, spaceIds);

        await ScopeAssert.RejectsAsync(
            () => service.SendInvitationAsync(Input(true)), ErrorType.Forbidden, AllSpacesForbidden);
        var selections = new int[][]
        {
            [],
            [matrix.RootA.Id],
            [matrix.ChildA2.Id],
            [matrix.ChildA1.Id, matrix.RootB.Id]
        };
        foreach (var selection in selections)
        {
            var exception = await Assert.ThrowsAsync<BusinessValidationException>(
                () => service.SendInvitationAsync(Input(false, selection)));
            Assert.Equal(SelectedSpaceIds, exception.Field);
        }

        Assert.Empty(_invitations.Sent);
    }

    [Fact]
    public async Task SendInvitation_AuthorizedChildAndGlobalAllSpaces_AreAccepted()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();

        await Service(matrix.ScopeA()).SendInvitationAsync(new SendAdminUserInvitationInput(
            $"davet-{Guid.NewGuid():N}@test.local", "Davetli", role.Id, false, [matrix.ChildA1.Id]));
        await Service(matrix.ScopeGlobal()).SendInvitationAsync(new SendAdminUserInvitationInput(
            $"davet-{Guid.NewGuid():N}@test.local", "Davetli", role.Id, true, []));

        Assert.Equal(2, _invitations.Sent.Count);
        Assert.Equal([matrix.ChildA1.Id], _invitations.Sent[0].SpaceIds);
        Assert.Equal("access-actor", _invitations.Sent[0].InvitedByUserId);
        Assert.False(_invitations.Sent[0].HasAccessToAllSpaces);
        Assert.True(_invitations.Sent[1].HasAccessToAllSpaces);
        Assert.Null(_invitations.Sent[1].SpaceIds);
    }
}
