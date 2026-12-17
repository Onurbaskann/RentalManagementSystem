using KiraTakip.Authorization;
using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using KiraTakip.Auditing;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Invitation;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Identity;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Reservations;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Repositories.Interfaces.Tenants;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Auditing;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Tenants;
using Microsoft.Extensions.Logging;
using KiraTakip.Models.Dtos.TenantUser;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Reservation;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Tenants;

public class TenantUserService(
    IApplicationUserRepository userRepository,
    IInvitationRepository invitationRepository,
    ITenantRepository tenantRepository,
    IRoleRepository roleRepository,
    IUserRoleRepository userRoleRepository,
    ILeaseRepository leaseRepository,
    IReservationRepository reservationRepository,
    IUserPermissionScopeRepository permissionScopeRepository,
    IApplicationUserManager userManager,
    IInvitationService invitationService,
    IAuditService auditService,
    IUserSecurityService userSecurityService,
    IPermissionScopeCacheInvalidator permissionScopeCache,
    IUserPermissionCacheInvalidator permissionCacheInvalidator,
    IUnitOfWork unitOfWork,
    IPermissionScopeReader scopeReader,
    ICurrentUserContext currentUserContext,
    ICurrentUserPermissions currentUserPermissions,
    ISpaceRepository spaceRepository,
    ISpaceScopeService spaceScopeService,
    ILogger<TenantUserService> logger,
    IBusinessClock clock) : ITenantUserService, ITransactionalService
{
    public async Task EnsureTenantManagerExistsAsync(
        EnsureTenantManagerExistsInput input,
        CancellationToken ct = default)
    {
        Guard.Conflict(
            !await userRepository.HasTenantManagerAsync(
                input.TenantId,
                input.ExcludedUserId,
                input.ExcludedRoleId,
                ct),
            "Sistemde en az bir aktif Kiracı Yetkilisi bulunmalıdır. Bu işlem onaylanamadı.",
            "TENANT_MANAGER_REQUIRED");
    }

    public async Task<TenantUsersPageDto> GetTenantUsersPageAsync(GetTenantUsersPageInput input)
    {
        await EnsureTenantAccessAsync(input.TenantId);
        var tenant = Guard.NotFound(
            await tenantRepository.GetActiveByIdAsync(input.TenantId),
            "Kiracı bulunamadı.",
            "TENANT_USER_TENANT_NOT_FOUND");
        var users = await userRepository.GetTenantUserPageAsync(input.TenantId, input.Query);
        var invitations = await invitationRepository.GetPendingTenantListAsync(
            input.TenantId,
            clock.Now);

        return new TenantUsersPageDto(tenant.DisplayName, users, invitations);
    }

    public async Task ToggleUserActiveAsync(ToggleTenantUserActiveInput input)
    {
        var actorUserId = RequireActorUserId();
        Guard.Forbidden(
            input.UserId == actorUserId,
            "Kendi hesabınızı pasif hale getiremezsiniz.",
            "TENANT_USER_SELF_DEACTIVATION");

        await EnsureTenantAccessAsync(input.TenantId);
        var user = Guard.NotFound(
            await userRepository.GetUserByIdAndTenantIdAsync(input.UserId, input.TenantId),
            "Kullanıcı bulunamadı.",
            "TENANT_USER_NOT_FOUND");
        await EnsureUserWithinActorScopeAsync(user.Id, user.HasAccessToAllSpaces);

        if (user.IsActive)
        {
            await EnsureTenantManagerExistsAsync(
                new EnsureTenantManagerExistsInput(input.TenantId, ExcludedUserId: user.Id));
        }

        user.IsActive = !user.IsActive;
        var updateResult = await userManager.UpdateAsync(user);
        Guard.Against(
            !updateResult.Succeeded,
            "Kullanıcı durumu güncellenemedi.",
            "TENANT_USER_STATUS_UPDATE_FAILED");

        await userSecurityService.UpdateStampAsync(user.Id);
        permissionScopeCache.InvalidateAfterCommit(user.Id);
        await auditService.LogAsync(
            user.IsActive ? AuditEventTypes.UserActivated : AuditEventTypes.UserDeactivated,
            AuditEntityTypes.ApplicationUser,
            user.Id,
            AuditDetails.Serialize(new { email = user.Email }));
    }

    public async Task CancelInvitationAsync(CancelTenantInvitationInput input)
    {
        await EnsureTenantAccessAsync(input.TenantId);
        var invitation = Guard.NotFound(
            await invitationRepository.GetByIdAndTenantIdAsync(input.InvitationId, input.TenantId),
            "Davetiye bulunamadı.",
            "TENANT_INVITATION_NOT_FOUND");
        await EnsureInvitationWithinActorScopeAsync(invitation);

        await invitationService.CancelAsync(new CancelInvitationInput(input.InvitationId));
    }

    public async Task ResendInvitationAsync(ResendTenantInvitationInput input)
    {
        await EnsureTenantAccessAsync(input.TenantId);
        var invitation = Guard.NotFound(
            await invitationRepository.GetByIdAndTenantIdAsync(input.InvitationId, input.TenantId),
            "Davetiye bulunamadı.",
            "TENANT_INVITATION_NOT_FOUND");
        await EnsureInvitationWithinActorScopeAsync(invitation);

        await invitationService.ResendAsync(new ResendInvitationInput(input.InvitationId));
    }

    public async Task<TenantInviteDataDto> GetInviteDataAsync(GetInviteDataInput input)
    {
        await EnsureTenantAccessAsync(input.TenantId);
        var tenant = Guard.NotFound(
            await tenantRepository.GetActiveByIdAsync(input.TenantId),
            "Kiracı bulunamadı.",
            "TENANT_USER_TENANT_NOT_FOUND");
        var roles = await roleRepository.GetActiveTenantRolesAsync(input.TenantId);
        var canAssignSystemRole = await CanAssignSystemRoleAsync(currentUserContext.UserId, RoleAssignmentOperation.Invitation);
        var visibleRoles = roles
            .Where(role => canAssignSystemRole
                || !role.IsSystemRole && role.Name != RoleNames.KiraciYoneticisi)
            .Select(role => new RoleLookupDto(role.Id, role.Name))
            .ToList();
        var spaces = await leaseRepository.GetActiveLeaseSpacesInScopeAsync(
            input.TenantId,
            scopeReader.SpaceScope);

        return new TenantInviteDataDto(
            tenant.DisplayName,
            visibleRoles,
            spaces,
            scopeReader.GlobalAccess,
            await BuildLeaseCoverageAsync(input.TenantId, spaces.Select(space => space.Id)));
    }

    public async Task SendInvitationAsync(SendTenantInvitationInput input)
    {
        var actorUserId = RequireActorUserId();
        InvitationInputGuards.EnsureSend(input.Email, input.FullName);
        await EnsureTenantAccessAsync(input.TenantId);
        var tenant = Guard.NotFound(
            await tenantRepository.GetActiveByIdAsync(input.TenantId),
            "Kiracı bulunamadı.",
            "TENANT_USER_TENANT_NOT_FOUND");

        var role = await roleRepository.GetTenantRoleByIdAsync(input.RoleId, input.TenantId);
        Guard.InvalidField(
            role == null,
            nameof(input.RoleId),
            "Geçersiz rol seçildi.",
            "TENANT_INVITATION_INVALID_ROLE");

        if (role.IsSystemRole || role.Name == RoleNames.KiraciYoneticisi)
        {
            var canAssign = await CanAssignSystemRoleAsync(actorUserId, RoleAssignmentOperation.Invitation);
            Guard.Forbidden(
                !canAssign,
                "Kiracı Yöneticisi rolü için davet gönderme yetkiniz bulunmamaktadır.",
                "TENANT_INVITATION_FORBIDDEN_ROLE");
        }

        var normalizedEmail = userManager.NormalizeEmail(input.Email.Trim());
        Guard.InvalidField(
            await userRepository.EmailExistsAsync(normalizedEmail),
            nameof(input.Email),
            "Bu e-posta adresiyle kayıtlı bir kullanıcı zaten bulunmaktadır.",
            "TENANT_INVITATION_EMAIL_IN_USE");
        Guard.InvalidField(
            await invitationRepository.HasPendingForTenantEmailAsync(
                input.TenantId,
                input.Email.Trim(),
                clock.Now),
            nameof(input.Email),
            "Bu e-posta adresi için bekleyen bir davet zaten bulunmaktadır.",
            "TENANT_INVITATION_ALREADY_PENDING");

        var actorScope = scopeReader.SpaceScope;
        var spaceIds = input.SpaceIds?.Distinct().ToList() ?? [];
        if (spaceIds.Count == 0)
        {
            // Boş seçim = tüm alanlar (D4: kiracının tüm alanları); yalnız tüm alanlara erişimi olan verebilir.
            Guard.InvalidField(
                !actorScope.HasGlobalAccess,
                nameof(input.SpaceIds),
                "Tüm alanlara erişim yalnızca tüm alanlara erişimi olan kullanıcılar tarafından verilebilir; en az bir alan seçin.",
                "TENANT_INVITATION_ALL_SPACES_FORBIDDEN");
        }
        else
        {
            var validSpaces = await leaseRepository.GetActiveLeaseSpacesInScopeAsync(input.TenantId, actorScope);
            var validSpaceIds = validSpaces.Select(space => space.Id).ToHashSet();
            Guard.InvalidField(
                spaceIds.Any(spaceId => !validSpaceIds.Contains(spaceId)),
                nameof(input.SpaceIds),
                "Geçersiz alan seçildi.",
                "TENANT_INVITATION_INVALID_SPACE");
        }

        await invitationService.SendAsync(new SendInvitationInput(
            input.Email.Trim(),
            input.FullName?.Trim(),
            input.RoleId,
            actorUserId,
            input.TenantId,
            HasAccessToAllSpaces: spaceIds.Count == 0,
            SpaceIds: spaceIds.Count == 0 ? null : spaceIds));
    }

    public async Task<InitialTenantInvitationResultDto> TrySendInitialRepresentativeInvitationAsync(
        SendInitialTenantRepresentativeInput input)
    {
        // Yalnız global yetkili kiracı oluşturma akışının iç adımı: sözleşmesiz kiracının ilk yetkilisini
        // yalnız global kullanıcı davet eder (E2).
        var actorUserId = RequireActorUserId();
        Guard.Forbidden(
            !scopeReader.GlobalAccess,
            "İlk yetkili davetini yalnızca tüm alanlara erişimi olan kullanıcılar gönderebilir.",
            "TENANT_INITIAL_INVITATION_REQUIRES_GLOBAL_ACCESS");
        Guard.Forbidden(
            !await currentUserPermissions.HasPermissionAsync(PermissionCatalog.Tenant.InviteInitialRepresentative),
            "İlk kiracı yetkilisi daveti gönderme yetkiniz yok.",
            "TENANT_INITIAL_INVITATION_NOT_PERMITTED");

        try
        {
            var tenantManagerRole = await roleRepository.GetAsync(role =>
                role.TenantId == null
                && role.Name == RoleNames.KiraciYoneticisi
                && role.IsActive);
            if (tenantManagerRole == null)
            {
                return new InitialTenantInvitationResultDto(false,
                    "Kiracı Yetkilisi rolü tanımlı değil; davet gönderilemedi. Kiracı > Kullanıcılar ekranından tekrar deneyebilirsiniz.");
            }

            await invitationService.SendAsync(new SendInvitationInput(
                input.Email,
                input.FullName,
                tenantManagerRole.Id,
                actorUserId,
                input.TenantId,
                HasAccessToAllSpaces: true));

            return new InitialTenantInvitationResultDto(true, null);
        }
        catch (Exception exception) when (IsExpectedInvitationFailure(exception))
        {
            logger.LogWarning(
                exception,
                "İlk yetkili daveti gönderilemedi. TenantId={TenantId}",
                input.TenantId);
            return new InitialTenantInvitationResultDto(false,
                "İlk yetkili daveti gönderilemedi; Kiracı > Kullanıcılar ekranından tekrar deneyebilirsiniz.");
        }
    }

    public async Task<TenantUserEditDataDto> GetTenantUserForEditAsync(
        GetTenantUserForEditInput input)
    {
        var actorUserId = RequireActorUserId();
        Guard.Forbidden(
            input.UserId == actorUserId,
            "Kendi hesabınızı bu ekrandan değiştiremezsiniz.",
            "TENANT_USER_SELF_EDIT");

        await EnsureTenantAccessAsync(input.TenantId);
        var user = Guard.NotFound(
            await userRepository.GetTenantUserForEditAsync(input.UserId, input.TenantId),
            "Kullanıcı bulunamadı.",
            "TENANT_USER_NOT_FOUND");
        await EnsureUserWithinActorScopeAsync(user.Id, user.HasAccessToAllSpaces);
        var roles = await GetEditRoleOptionsAsync(new GetEditRoleOptionsInput(input.TenantId));
        var (leaseSpaces, reservableSpaces) = await GetAssignableSpacesAsync(
            input.TenantId,
            scopeReader.SpaceScope);
        var selectedSpaceIds = await permissionScopeRepository.GetScopeIdsAsync(
            user.Id,
            ScopeType.Space);

        return new TenantUserEditDataDto(
            user.Id,
            user.FullName,
            user.Email,
            user.IsActive,
            user.RoleId,
            user.HasAccessToAllSpaces,
            selectedSpaceIds,
            roles,
            leaseSpaces,
            reservableSpaces,
            scopeReader.GlobalAccess,
            await BuildLeaseCoverageAsync(
                input.TenantId,
                leaseSpaces.Select(space => space.Id).Concat(reservableSpaces.Select(space => space.Id))));
    }

    public async Task EditTenantUserAsync(EditTenantUserInput input)
    {
        var actorUserId = RequireActorUserId();
        Guard.Forbidden(
            input.UserId == actorUserId,
            "Kendi hesabınızı bu ekrandan değiştiremezsiniz.",
            "TENANT_USER_SELF_EDIT");

        await EnsureTenantAccessAsync(input.TenantId);
        var actorScope = scopeReader.SpaceScope;
        var user = Guard.NotFound(
            await userRepository.GetUserByIdAndTenantIdAsync(input.UserId, input.TenantId),
            "Kullanıcı bulunamadı.",
            "TENANT_USER_NOT_FOUND");
        await EnsureUserWithinActorScopeAsync(user.Id, user.HasAccessToAllSpaces);
        var currentRole = await userRoleRepository.GetUserRoleInfoAsync(user.Id);
        var newRole = await roleRepository.GetTenantRoleByIdAsync(input.RoleId, input.TenantId);
        Guard.InvalidField(
            newRole == null,
            nameof(input.RoleId),
            "Geçersiz rol seçildi.",
            "TENANT_USER_INVALID_ROLE");

        var roleChanged = currentRole?.RoleId != input.RoleId;

        var changesSystemRole = roleChanged
            && (newRole!.IsSystemRole
                || newRole.Name == RoleNames.KiraciYoneticisi
                || currentRole?.RoleName == RoleNames.KiraciYoneticisi);

        if (changesSystemRole)
        {
            var canAssign = await CanAssignSystemRoleAsync(actorUserId, RoleAssignmentOperation.UserEdit);
            Guard.Forbidden(
                !canAssign,
                "Kiracı Yöneticisi rolünü değiştirmek için gerekli işlem yetkiniz bulunmamaktadır.",
                "TENANT_USER_ROLE_ASSIGNMENT_FORBIDDEN");
        }

        var previousSpaceIds = await permissionScopeRepository.GetScopeIdsAsync(
            user.Id,
            ScopeType.Space);
        List<int> selectedSpaceIds;
        if (input.HasAccessToAllSpaces)
        {
            Guard.Forbidden(
                !actorScope.HasGlobalAccess,
                "Tüm alanlara erişim yalnızca tüm alanlara erişimi olan kullanıcılar tarafından verilebilir.",
                "TENANT_USER_ALL_SPACES_FORBIDDEN");
            selectedSpaceIds = [];
        }
        else
        {
            // S2: kapsam dışı eski atamalar korunur; yeni/kalan seçimler yalnız yapanın kapsamından atanabilir.
            var pathById = actorScope.HasGlobalAccess
                ? new Dictionary<int, string>()
                : (await spaceRepository.GetActiveOptionsAsync()).ToDictionary(space => space.Id, space => space.Path);
            var preservedIds = SpaceAssignmentPolicy.GetPreservedIds(actorScope, previousSpaceIds, pathById);
            var requestedIds = input.SpaceIds.Distinct().Where(id => !preservedIds.Contains(id)).ToList();

            var (leaseSpaces, reservableSpaces) = await GetAssignableSpacesAsync(input.TenantId, actorScope);
            var assignableSpaceIds = leaseSpaces.Select(space => space.Id)
                .Concat(reservableSpaces.Select(space => space.Id))
                .ToHashSet();
            selectedSpaceIds = requestedIds.Concat(preservedIds).Distinct().ToList();
            Guard.InvalidField(
                selectedSpaceIds.Count == 0
                    || requestedIds.Any(spaceId => !assignableSpaceIds.Contains(spaceId)),
                nameof(input.SpaceIds),
                "Seçilen alanlardan en az biri bu kullanıcıya atanamaz.",
                "TENANT_USER_INVALID_SPACE_SCOPE");
        }

        if (roleChanged
            && currentRole?.RoleName == RoleNames.KiraciYoneticisi
            && newRole!.Name != RoleNames.KiraciYoneticisi)
        {
            await EnsureTenantManagerExistsAsync(
                new EnsureTenantManagerExistsInput(input.TenantId, ExcludedUserId: user.Id));
        }

        if (roleChanged)
        {
            var existingRoles = await userRoleRepository.GetAllByUserIgnoringFiltersAsync(user.Id);
            userRoleRepository.RemoveRange(existingRoles);
            await userRoleRepository.AddAsync(new UserRole
            {
                UserId = user.Id,
                RoleId = input.RoleId,
                CreatedBy = actorUserId
            });
        }

        user.AdSoyad = input.FullName.Trim();
        var previousGlobalAccess = user.HasAccessToAllSpaces;
        user.HasAccessToAllSpaces = input.HasAccessToAllSpaces;
        var updateResult = await userManager.UpdateAsync(user);
        Guard.InvalidField(
            !updateResult.Succeeded,
            nameof(input.FullName),
            "Kullanıcı güncellenemedi.",
            "TENANT_USER_UPDATE_FAILED");
        await permissionScopeRepository.ReplaceAsync(user.Id, selectedSpaceIds);
        await unitOfWork.SaveChangesAsync();

        if (roleChanged)
        {
            permissionCacheInvalidator.InvalidateAfterCommit(user.Id);
            await auditService.LogAsync(
                AuditEventTypes.UserRoleChanged,
                AuditEntityTypes.ApplicationUser,
                user.Id,
                AuditDetails.Serialize(new { tenantId = input.TenantId }));
        }

        await userSecurityService.UpdateStampAsync(user.Id);
        permissionScopeCache.InvalidateAfterCommit(user.Id);

        if (previousGlobalAccess != input.HasAccessToAllSpaces
            || !previousSpaceIds.Order().SequenceEqual(selectedSpaceIds.Order()))
        {
            await auditService.LogAsync(
                AuditEventTypes.UserScopeChanged,
                AuditEntityTypes.ApplicationUser,
                user.Id,
                AuditDetails.Serialize(new
                {
                    tenantId = input.TenantId,
                    hasAccessToAllSpaces = input.HasAccessToAllSpaces,
                    spaceCount = selectedSpaceIds.Count
                }));
        }
    }

    public async Task<List<RoleLookupDto>> GetEditRoleOptionsAsync(GetEditRoleOptionsInput input)
    {
        await EnsureTenantAccessAsync(input.TenantId);
        var roles = await roleRepository.GetActiveTenantRolesAsync(input.TenantId);
        var canAssignSystemRole = await CanAssignSystemRoleAsync(currentUserContext.UserId, RoleAssignmentOperation.UserEdit);
        return roles
            .Where(role => canAssignSystemRole
                || !role.IsSystemRole && role.Name != RoleNames.KiraciYoneticisi)
            .Select(role => new RoleLookupDto(role.Id, role.Name))
            .ToList();
    }

    private string RequireActorUserId()
    {
        var actorUserId = currentUserContext.UserId;
        Guard.Forbidden(
            string.IsNullOrWhiteSpace(actorUserId),
            "Geçersiz işlem kullanıcısı.",
            "TENANT_USER_INVALID_ACTOR");
        return actorUserId!;
    }

    private async Task<bool> CanAssignSystemRoleAsync(string? actorUserId, RoleAssignmentOperation operation)
    {
        if (string.IsNullOrWhiteSpace(actorUserId))
            return false;

        var actor = await userRepository.GetByIdAsync(actorUserId);
        if (actor == null)
            return false;

        if (actor.UserType != UserType.Internal)
            return false;

        if (actor.IsSuperAdmin)
            return true;

        var permissions = await userRoleRepository.GetPermissionsAsync(actor.Id);
        var (modulePermission, actionPermission) = operation switch
        {
            RoleAssignmentOperation.Invitation =>
                (PermissionCatalog.Invitation.Module, PermissionCatalog.Invitation.Create),
            _ => (PermissionCatalog.User.Module, PermissionCatalog.User.Edit)
        };

        return permissions.Contains(modulePermission) && permissions.Contains(actionPermission);
    }

    /// <summary>
    /// İç kullanıcı: kapsamındaki kiracı (D2/D3, sözleşmesiz kiracı yalnız global). Kiracı portalı: yalnız kendi
    /// kiracısı. Kiracının varlığı/aktifliği çağıran metotta NotFound olarak ayrıca doğrulanır.
    /// </summary>
    private async Task EnsureTenantAccessAsync(int tenantId)
    {
        if (currentUserContext.IsKiraciUser)
        {
            Guard.Forbidden(
                currentUserContext.TenantId != tenantId,
                "Yalnızca kendi kiracınızın kullanıcılarını yönetebilirsiniz.",
                "TENANT_USER_TENANT_FORBIDDEN");
            return;
        }

        var scope = scopeReader.SpaceScope;
        if (scope.HasGlobalAccess)
            return;

        Guard.Forbidden(
            !await tenantRepository.IsInScopeAsync(tenantId, scope),
            "Bu kiracı yetki kapsamınız dışındadır.",
            "TENANT_USER_TENANT_OUT_OF_SCOPE");
    }

    /// <summary>D1 (kiracı kullanıcıları, Onur 2026-11-30): kapsamlı yapan yalnız kapsamı kendi kapsamının içinde kalan kullanıcıya dokunabilir.</summary>
    private async Task EnsureUserWithinActorScopeAsync(string targetUserId, bool targetHasAccessToAllSpaces)
    {
        var actorScope = scopeReader.SpaceScope;
        if (actorScope.HasGlobalAccess)
            return;

        var account = await userRepository.GetScopeAccountAsync(targetUserId);
        var targetGlobal = account?.HasGlobalAccess ?? targetHasAccessToAllSpaces;
        var targetSpaceIds = targetGlobal
            ? []
            : await permissionScopeRepository.GetScopeIdsAsync(targetUserId, ScopeType.Space);
        var targetScope = await spaceScopeService.BuildAsync(new BuildTargetSpaceScopeInput(targetGlobal, targetSpaceIds));
        Guard.Forbidden(
            !SpaceAssignmentPolicy.IsWithin(actorScope, targetScope),
            "Bu kullanıcının erişim kapsamı sizin kapsamınızın dışına çıkıyor.",
            "TENANT_USER_TARGET_OUT_OF_SCOPE");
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
            "TENANT_INVITATION_OUT_OF_SCOPE");
    }

    private static bool IsExpectedInvitationFailure(Exception exception)
        => exception is BusinessException
            or InvalidOperationException
            or IOException
            or System.Net.Sockets.SocketException
            or TimeoutException
            || exception.GetType().Namespace?.StartsWith("MailKit", StringComparison.Ordinal) == true
            || exception.GetType().Namespace?.StartsWith("MimeKit", StringComparison.Ordinal) == true;

    private async Task<List<TenantLeaseCoverageDto>> BuildLeaseCoverageAsync(int tenantId, IEnumerable<int> optionIds)
    {
        var options = optionIds.ToHashSet();
        var leases = await leaseRepository.GetTenantLeaseCoverageAsync(tenantId, scopeReader.SpaceScope);
        return leases
            .Select(lease => new TenantLeaseCoverageDto(
                lease.LeaseNo,
                lease.AreaPaths.Select(path => SpaceTreePolicy.GetCoveringIds(path, options)).ToList()))
            .ToList();
    }

    private async Task<(List<LeaseSpaceOptionDto> LeaseSpaces, List<ReservationSpaceOptionDto> ReservableSpaces)>
        GetAssignableSpacesAsync(int tenantId, SpaceAccessScope accessScope)
    {
        var leaseSpaces = await leaseRepository.GetActiveLeaseSpacesInScopeAsync(tenantId, accessScope);
        var reservableSpaces = await reservationRepository.GetReservableSpacesAsync(accessScope);

        var leaseSpaceIds = leaseSpaces.Select(space => space.Id).ToHashSet();
        reservableSpaces = reservableSpaces
            .Where(space => !leaseSpaceIds.Contains(space.Id))
            .ToList();
        return (leaseSpaces, reservableSpaces);
    }
}
