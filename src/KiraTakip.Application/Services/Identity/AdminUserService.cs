using KiraTakip.Data;
using KiraTakip.Auditing;
using KiraTakip.Domain.Identity;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Invitation;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Auditing;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Models.Dtos.AdminUser;

namespace KiraTakip.Services.Identity;

public class AdminUserService(
    IApplicationUserRepository userRepository,
    IRoleRepository roleRepository,
    IInvitationRepository invitationRepository,
    IUserRoleRepository userRoleRepository,
    IUserPermissionScopeRepository userPermissionScopeRepository,
    IUnitOfWork unitOfWork,
    IApplicationUserManager userManager,
    ISpaceService spaceService,
    IPermissionService permissionService,
    IUserRoleService userRoleService,
    IInvitationService invitationService,
    IAuditService auditService,
    IPermissionScopeCacheInvalidator scopeCache,
    IPermissionScopeReader scopeReader,
    ISpaceScopeService spaceScopeService,
    ICurrentUserContext currentUserContext) : IAdminUserService
{
    private string ResolveActor()
    {
        var actorUserId = currentUserContext.UserId;
        Guard.Forbidden(
            string.IsNullOrWhiteSpace(actorUserId),
            "Geçersiz işlem kullanıcısı.",
            "AdminUser.InvalidActor");
        return actorUserId!;
    }

    public async Task<AdminUserIndexDto> GetIndexAsync()
    {
        var internalUsers = await userRepository.GetInternalAdminUsersAsync();

        var internalItems = new List<AdminUserListItemDto>();
        foreach (var user in internalUsers)
        {
            var roles = await userRoleService.GetUserRolesAsync(user.Id);
            internalItems.Add(new AdminUserListItemDto(
                user.Id,
                user.FullName ?? user.Email ?? "—",
                user.Email ?? "—",
                roles.FirstOrDefault() ?? "—",
                user.IsActive));
        }

        var tenantUsers = await userRepository.GetAdminTenantUsersAsync();

        var tenantItems = new List<AdminTenantUserListItemDto>();
        foreach (var user in tenantUsers)
        {
            var role = await userRoleRepository.GetUserRoleInfoAsync(user.Id);

            tenantItems.Add(new AdminTenantUserListItemDto(
                user.Id,
                user.FullName ?? user.Email ?? "—",
                user.Email ?? "—",
                user.TenantId,
                user.TenantName ?? "—",
                role?.RoleName ?? "—",
                user.IsActive));
        }

        var pendingInvitations = (await invitationService.GetPendingAsync())
            .Select(invitation => new AdminPendingInvitationDto(
                invitation.Id,
                invitation.Email,
                invitation.FullName,
                invitation.ExpiresAt))
            .ToList();

        return new AdminUserIndexDto(internalItems, tenantItems, pendingInvitations);
    }

    public async Task<AdminUserIndexPageDto> GetIndexPageAsync(GetAdminUserIndexPageInput input)
    {
        var inactiveTabQuery = new TableQuery { Page = 1, Size = input.Query.SafeSize };
        var internalUsers = await userRepository.GetInternalAdminUsersPageAsync(
            input.TenantUsersTab ? inactiveTabQuery : input.Query);
        var tenantUsers = await userRepository.GetAdminTenantUsersPageAsync(
            input.TenantUsersTab ? input.Query : inactiveTabQuery);
        var pendingInvitations = (await invitationService.GetPendingAsync())
            .Select(invitation => new AdminPendingInvitationDto(
                invitation.Id,
                invitation.Email,
                invitation.FullName,
                invitation.ExpiresAt))
            .ToList();

        return new AdminUserIndexPageDto(internalUsers, tenantUsers, pendingInvitations);
    }

    public async Task<AdminUserFormOptionsDto> GetFormOptionsAsync()
    {
        var roles = await roleRepository.GetActiveInternalRoleOptionsAsync();

        var spaces = await GetAssignableSpacesAsync();

        return new AdminUserFormOptionsDto(roles, spaces, scopeReader.GlobalAccess);
    }

    public async Task<AdminUserEditDataDto?> GetEditDataAsync(GetAdminUserEditDataInput input)
    {
        var actorUserId = ResolveActor();
        var user = await userManager.FindByIdAsync(input.UserId);
        if (!IsManagedInternalUser(user)) return null;
        var managedUser = user!;

        var selectedSpaceIds = await userPermissionScopeRepository
            .GetScopeIdsAsync(managedUser.Id, ScopeType.Space);
        await EnsureTargetWithinActorScopeAsync(managedUser, selectedSpaceIds);
        var roleId = await userRoleRepository.GetFirstRoleIdAsync(managedUser.Id) ?? 0;
        var options = await GetFormOptionsAsync();
        var preservedCount = SpaceAssignmentPolicy.GetPreservedIds(
            scopeReader.SpaceScope,
            selectedSpaceIds,
            options.Spaces.ToDictionary(space => space.Id, space => space.Path)).Count;

        return new AdminUserEditDataDto(
            managedUser.Id,
            managedUser.AdSoyad ?? string.Empty,
            managedUser.Email ?? string.Empty,
            roleId,
            managedUser.IsActive,
            managedUser.Id == actorUserId,
            managedUser.HasAccessToAllSpaces,
            selectedSpaceIds,
            options,
            preservedCount);
    }

    [Transactional]
    public async Task UpdateAsync(UpdateAdminUserInput input)
    {
        var actorUserId = ResolveActor();
        var user = await userManager.FindByIdAsync(input.UserId);
        user = Guard.NotFound(
            IsManagedInternalUser(user) ? user : null,
            "Kullanıcı bulunamadı.");

        Guard.InvalidField(
            await roleRepository.GetActiveInternalByIdAsync(input.RoleId) == null,
            nameof(input.RoleId),
            "Geçersiz rol seçildi.");

        var currentRoleId = await userRoleRepository.GetFirstRoleIdAsync(user.Id) ?? 0;
        Guard.Forbidden(
            user.Id == actorUserId && currentRoleId != input.RoleId,
            "Kendi rolünüzü değiştiremezsiniz.",
            nameof(input.RoleId));

        var previousSpaceIds = await userPermissionScopeRepository
            .GetScopeIdsAsync(user.Id, ScopeType.Space);
        await EnsureTargetWithinActorScopeAsync(user, previousSpaceIds);
        var spaceScopeIds = await GetValidatedScopeIdsAsync(
            input.HasAccessToAllSpaces,
            input.SpaceIds,
            previousSpaceIds);

        await userRoleService.RemoveAllRolesAsync(user.Id);
        await userRoleService.AddRoleByRolIdAsync(user.Id, input.RoleId, actorUserId);
        await permissionService.SetUserPermissionsAsync(user.Id, Array.Empty<string>());

        user.AdSoyad = input.FullName;
        user.HasAccessToAllSpaces = input.HasAccessToAllSpaces;
        await userManager.UpdateAsync(user);

        await SetScopeAsync(user.Id, spaceScopeIds);
    }

    [Transactional]
    public async Task ToggleActiveAsync(ToggleAdminUserActiveInput input)
    {
        var actorUserId = ResolveActor();
        var user = await userManager.FindByIdAsync(input.UserId);
        user = Guard.NotFound(
            IsManagedInternalUser(user) ? user : null,
            "Kullanıcı bulunamadı.");

        Guard.Forbidden(
            user.Id == actorUserId,
            "Kendi hesabınızı pasif hale getiremezsiniz.");
        await EnsureTargetWithinActorScopeAsync(
            user,
            await userPermissionScopeRepository.GetScopeIdsAsync(user.Id, ScopeType.Space));

        user.IsActive = !user.IsActive;

        await userManager.UpdateAsync(user);
        await userManager.UpdateSecurityStampAsync(user);

        var eventType = user.IsActive ? AuditEventTypes.UserActivated : AuditEventTypes.UserDeactivated;
        await auditService.LogAsync(eventType, AuditEntityTypes.ApplicationUser, user.Id,
            AuditDetails.Serialize(new { email = user.Email }));
    }

    public async Task SendInvitationAsync(SendAdminUserInvitationInput input)
    {
        var actorUserId = ResolveActor();
        InvitationInputGuards.EnsureSend(input.Email, input.FullName);

        var existingUser = await userManager.FindByEmailAsync(input.Email);
        Guard.InvalidField(
            existingUser != null,
            nameof(input.Email),
            "Bu e-posta adresi sistemde kayıtlı bir kullanıcıya ait.");

        Guard.InvalidField(
            await roleRepository.GetActiveInternalByIdAsync(input.RoleId) == null,
            nameof(input.RoleId),
            "Geçersiz rol seçildi.");

        var validatedSpaceIds = await GetValidatedScopeIdsAsync(
            input.HasAccessToAllSpaces,
            input.SpaceIds,
            []);
        var spaceIds = input.HasAccessToAllSpaces ? null : validatedSpaceIds;

        await invitationService.SendAsync(new SendInvitationInput(
            input.Email,
            input.FullName,
            input.RoleId,
            actorUserId,
            HasAccessToAllSpaces: input.HasAccessToAllSpaces,
            SpaceIds: spaceIds));
    }

    public async Task CancelInvitationAsync(CancelAdminUserInvitationInput input)
    {
        var invitation = Guard.NotFound(
            await invitationRepository.GetInternalByIdAsync(input.InvitationId),
            "Davetiye bulunamadı.");
        await EnsureInvitationWithinActorScopeAsync(invitation);

        await invitationService.CancelAsync(new CancelInvitationInput(input.InvitationId));
    }

    public async Task ResendInvitationAsync(ResendAdminUserInvitationInput input)
    {
        var invitation = Guard.NotFound(
            await invitationRepository.GetInternalByIdAsync(input.InvitationId),
            "Davetiye bulunamadı.");
        await EnsureInvitationWithinActorScopeAsync(invitation);

        await invitationService.ResendAsync(new ResendInvitationInput(input.InvitationId));
    }

    private async Task<List<SpaceOptionDto>> GetAssignableSpacesAsync()
        => (await spaceService.GetActiveOptionsAsync())
            .Where(space => scopeReader.IsSpaceInScope(space.Path))
            .ToList();

    /// <summary>
    /// S2: "tüm alanlar" ve boş seçim yalnız global yapana; kapsamlı yapan yalnız kendi kapsamındaki alanları
    /// (kendisi ya da alt alanı) atar, kapsam dışı eski atamalar korunur (formdan gelmese de), kapsam dışı yeni
    /// Id reddedilir.
    /// </summary>
    private async Task<List<int>> GetValidatedScopeIdsAsync(
        bool hasAccessToAllSpaces,
        IReadOnlyList<int> spaceIds,
        IReadOnlyCollection<int> previousSpaceIds)
    {
        var actorScope = scopeReader.SpaceScope;
        if (hasAccessToAllSpaces)
        {
            Guard.Forbidden(
                !actorScope.HasGlobalAccess,
                "Tüm alanlara erişim yalnızca tüm alanlara erişimi olan yöneticiler tarafından verilebilir.",
                "ADMIN_USER_ALL_SPACES_FORBIDDEN");
            return [];
        }

        var activeSpaces = await spaceService.GetActiveOptionsAsync();
        var pathById = activeSpaces.ToDictionary(space => space.Id, space => space.Path);
        var preservedIds = SpaceAssignmentPolicy.GetPreservedIds(actorScope, previousSpaceIds, pathById);
        var requestedIds = spaceIds.Distinct().Where(id => !preservedIds.Contains(id)).ToList();
        Guard.InvalidField(
            requestedIds.Any(id => !pathById.TryGetValue(id, out var path) || !actorScope.Includes(path)),
            "SelectedSpaceIds",
            "Geçersiz alan seçildi.");

        var finalIds = requestedIds.Concat(preservedIds).Distinct().ToList();
        Guard.InvalidField(
            !actorScope.HasGlobalAccess && finalIds.Count == 0,
            "SelectedSpaceIds",
            "En az bir alan seçilmelidir.");
        return finalIds;
    }

    /// <summary>D1: kapsamlı yönetici yalnız kapsamı kendi kapsamının içinde kalan kullanıcıya dokunabilir.</summary>
    private async Task EnsureTargetWithinActorScopeAsync(
        ApplicationUser target,
        IReadOnlyCollection<int> targetSpaceIds)
    {
        var actorScope = scopeReader.SpaceScope;
        if (actorScope.HasGlobalAccess)
            return;

        var account = await userRepository.GetScopeAccountAsync(target.Id);
        var targetGlobal = account?.HasGlobalAccess ?? target.HasAccessToAllSpaces;
        var targetScope = await spaceScopeService.BuildAsync(new BuildTargetSpaceScopeInput(
            targetGlobal,
            targetGlobal ? [] : targetSpaceIds));
        Guard.Forbidden(
            !SpaceAssignmentPolicy.IsWithin(actorScope, targetScope),
            "Bu kullanıcının erişim kapsamı sizin kapsamınızın dışına çıkıyor.",
            "ADMIN_USER_TARGET_OUT_OF_SCOPE");
    }

    private async Task EnsureInvitationWithinActorScopeAsync(Invitation invitation)
    {
        var actorScope = scopeReader.SpaceScope;
        if (actorScope.HasGlobalAccess)
            return;

        var ids = string.IsNullOrWhiteSpace(invitation.SpaceIds)
            ? []
            : System.Text.Json.JsonSerializer.Deserialize<List<int>>(invitation.SpaceIds) ?? [];
        var invitationScope = await spaceScopeService.BuildAsync(new BuildTargetSpaceScopeInput(
            invitation.HasAccessToAllSpaces,
            invitation.HasAccessToAllSpaces ? [] : ids));
        Guard.Forbidden(
            !SpaceAssignmentPolicy.IsWithin(actorScope, invitationScope),
            "Bu davetin erişim kapsamı sizin kapsamınızın dışına çıkıyor.",
            "ADMIN_USER_INVITATION_OUT_OF_SCOPE");
    }

    private static bool IsManagedInternalUser(ApplicationUser? user)
        => user is { IsSuperAdmin: false, UserType: UserType.Internal, TenantId: null };

    private async Task SetScopeAsync(string userId, List<int> spaceIds)
    {
        await userPermissionScopeRepository.ReplaceAsync(userId, spaceIds);
        await unitOfWork.SaveChangesAsync();

        scopeCache.InvalidateAfterCommit(userId);

        var details = AuditDetails.Serialize(new
        {
            spaceCount = spaceIds.Count,
            cleared = spaceIds.Count == 0
        });

        await auditService.LogAsync(AuditEventTypes.UserScopeChanged, AuditEntityTypes.ApplicationUser, userId, details);
    }
}
