using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Authorization;
using KiraTakip.Data;
using KiraTakip.Auditing;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Auditing;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Tenants;
using KiraTakip.Models.Dtos.Role;
using KiraTakip.Models.Dtos.TenantUser;

namespace KiraTakip.Services.Identity;

public class RoleService(
    IRoleRepository roleRepository,
    IRolePermissionRepository rolePermissionRepository,
    IUserRoleRepository userRoleRepository,
    IAuditService auditService,
    IUserSecurityService securityService,
    ITenantUserService tenantUserService,
    IUserPermissionCacheInvalidator permissionCacheInvalidator,
    IUnitOfWork uow,
    IBusinessClock clock,
    ICurrentUserContext currentUserContext
) : IRoleService, ITransactionalService
{
    private (string ActorUserId, int TenantId) ResolveTenantActor()
    {
        var actorUserId = currentUserContext.UserId;
        Guard.Forbidden(
            string.IsNullOrWhiteSpace(actorUserId),
            "Geçersiz işlem kullanıcısı.",
            "TENANT_ROLE_INVALID_ACTOR");
        var tenantId = currentUserContext.TenantId;
        Guard.Forbidden(
            !tenantId.HasValue,
            "Kiracı bağlamı bulunamadı.",
            "TENANT_ROLE_INVALID_TENANT");
        return (actorUserId!, tenantId!.Value);
    }

    public Task<List<Role>> GetInternalRolesAsync()
        => roleRepository.GetAllAsync(r => r.Scope == RoleScope.Internal && !r.IsDeleted,
                                q => q.OrderBy(r => r.IsSystemRole ? 0 : 1).ThenBy(r => r.Name));

    public async Task<List<RoleListItemDto>> GetInternalRolesWithDetailsAsync()
    {
        var roller = await GetInternalRolesAsync();
        var list = new List<RoleListItemDto>();

        foreach (var r in roller)
        {
            var userCount = await userRoleRepository.CountUsersInRoleAsync(r.Id);
            var permissions = await rolePermissionRepository.GetPermissionsForRoleAsync(r.Id);
            list.Add(new RoleListItemDto(
                r.Id,
                r.Name,
                r.Description,
                r.IsSystemRole,
                r.IsActive,
                userCount,
                permissions.Count
            ));
        }

        return list;
    }

    public Task<PagedResult<RoleListItemDto>> GetInternalRolesWithDetailsPagedAsync(TableQuery query)
        => roleRepository.GetInternalRolesWithDetailsPagedAsync(query);

    public Task<Role?> GetRoleByIdAsync(GetRoleByIdInput input)
        => roleRepository.GetAsync(r =>
            r.Id == input.Id &&
            r.Scope == RoleScope.Internal &&
            !r.IsDeleted);

    public async Task<Role> CreateRoleAsync(CreateRoleInput input)
    {
        RoleInputGuards.Ensure(input.Name, input.Description);

        Guard.InvalidField(
            input.Name == RoleNames.KiraciYoneticisi,
            nameof(input.Name),
            $"'{RoleNames.KiraciYoneticisi}' adı iç roller için kullanılamaz.");

        Guard.InvalidField(
            await roleRepository.AnyAsync(r => r.Name == input.Name && r.Scope == RoleScope.Internal && !r.IsDeleted),
            nameof(input.Name),
            $"'{input.Name}' adında bir rol zaten mevcut.");

        var rol = new Role
        {
            Name = input.Name,
            Description = input.Description,
            Scope = RoleScope.Internal,
            IsSystemRole = false,
            IsActive = true,
            CreatedBy = input.CreatedBy,
            CreatedAt = clock.Now
        };
        await roleRepository.AddAsync(rol);
        await uow.SaveChangesAsync();
        await auditService.LogAsync(AuditEventTypes.RoleCreated, AuditEntityTypes.Role, rol.Id.ToString(),
            AuditDetails.Serialize(new { name = input.Name }));

        return rol;
    }

    public async Task UpdateRoleAsync(UpdateRoleInput input)
    {
        RoleInputGuards.Ensure(input.Name, input.Description);

        var rol = Guard.NotFound(
            await roleRepository.GetAsync(r =>
                r.Id == input.Id &&
                r.Scope == RoleScope.Internal &&
                !r.IsDeleted),
            "Rol bulunamadı.");

        if (!rol.IsSystemRole)
        {
            Guard.InvalidField(
                input.Name == RoleNames.KiraciYoneticisi,
                nameof(input.Name),
                $"'{RoleNames.KiraciYoneticisi}' adı iç roller için kullanılamaz.");

            Guard.InvalidField(
                await roleRepository.AnyAsync(r =>
                    r.Name == input.Name &&
                    r.Id != input.Id &&
                    r.Scope == RoleScope.Internal &&
                    !r.IsDeleted),
                nameof(input.Name),
                $"'{input.Name}' adında bir rol zaten mevcut.");

            rol.Name = input.Name;
        }

        rol.Description = input.Description;

        await uow.SaveChangesAsync();
        await auditService.LogAsync(AuditEventTypes.RoleUpdated, AuditEntityTypes.Role, input.Id.ToString(),
            AuditDetails.Serialize(new { name = rol.Name }));
    }

    public async Task DeleteRoleAsync(DeleteRoleInput input)
    {
        var rol = Guard.NotFound(
            await roleRepository.GetAsync(r =>
                r.Id == input.Id &&
                r.Scope == RoleScope.Internal &&
                !r.IsDeleted),
            "Rol bulunamadı.");

        Guard.Conflict(rol.IsSystemRole, "Sistem rolleri silinemez.");

        Guard.Conflict(
            await userRoleRepository.HasAnyUsersInRoleAsync(input.Id),
            "Bu role atanmış kullanıcı var. Önce kullanıcıların rolünü değiştirin.");

        await roleRepository.DeleteAsync(input.Id);
        await uow.SaveChangesAsync();
        await auditService.LogAsync(AuditEventTypes.RoleDeleted, AuditEntityTypes.Role, input.Id.ToString(),
            AuditDetails.Serialize(new { name = rol.Name }));
    }

    public Task<List<string>> GetRolePermissionsAsync(GetRolePermissionsInput input)
        => rolePermissionRepository.GetPermissionsForRoleAsync(input.RoleId);

    public async Task SetRolePermissionsAsync(SetRolePermissionsInput input)
    {
        var rol = Guard.NotFound(
            await roleRepository.GetAsync(r => r.Id == input.RoleId && !r.IsDeleted),
            "Rol bulunamadı.");

        var allowedPermissions = rol.Scope == RoleScope.Internal
            ? PermissionCatalog.InternalAll
            : PermissionCatalog.TenantAll;

        Guard.InvalidField(
            input.Permissions.Any(permission => !allowedPermissions.Contains(permission)),
            nameof(input.Permissions),
            "Geçersiz izin seçimi.");

        var existing = await rolePermissionRepository.GetForRoleAsync(input.RoleId);
        await rolePermissionRepository.RemoveRangeAsync(existing);

        var validPerms = input.Permissions.Distinct();
        var toAdd = validPerms.Select(perm => new RolePermission { RoleId = input.RoleId, Permission = perm });

        await rolePermissionRepository.AddRangeAsync(toAdd);
        var affectedUserIds = await userRoleRepository.GetUserIdsByRoleIdAsync(input.RoleId);
        await uow.SaveChangesAsync();

        permissionCacheInvalidator.InvalidateManyAfterCommit(affectedUserIds);
        await securityService.UpdateStampForRoleUsersAsync(input.RoleId);

        await auditService.LogAsync(AuditEventTypes.RolePermissionChanged, AuditEntityTypes.Role, input.RoleId.ToString(),
            AuditDetails.Serialize(new { updatedBy = input.UpdatedBy }));
    }

    public Task<List<RoleListItemDto>> GetTenantRolesWithDetailsAsync()
        => roleRepository.GetTenantRolesWithDetailsAsync(ResolveTenantActor().TenantId);

    public Task<PagedResult<RoleListItemDto>> GetTenantRolesWithDetailsPagedAsync(TableQuery query)
        => roleRepository.GetTenantRolesWithDetailsPagedAsync(ResolveTenantActor().TenantId, query);

    public async Task<TenantRoleEditDto> GetTenantRoleForEditAsync(
        GetTenantRoleForEditInput input)
    {
        var (_, tenantId) = ResolveTenantActor();
        return Guard.NotFound(
            await roleRepository.GetTenantRoleForEditAsync(input.Id, tenantId),
            "Rol bulunamadı.",
            "TENANT_ROLE_NOT_FOUND");
    }

    public async Task CreateTenantRoleAsync(CreateTenantRoleInput input)
    {
        var (actorUserId, tenantId) = ResolveTenantActor();
        RoleInputGuards.Ensure(input.Name, input.Description);
        EnsureValidTenantPermissions(input.SelectedPermissions);

        Guard.InvalidField(
            await roleRepository.AnyAsync(r => r.TenantId == tenantId && r.Name == input.Name && !r.IsDeleted),
            nameof(input.Name),
            $"'{input.Name}' adında bir rol zaten mevcut.",
            "TENANT_ROLE_NAME_CONFLICT");

        var role = new Role
        {
            Name = input.Name,
            Description = input.Description,
            Scope = RoleScope.Tenant,
            TenantId = tenantId,
            IsSystemRole = false,
            IsActive = true,
            CreatedBy = actorUserId,
            CreatedAt = clock.Now
        };
        await roleRepository.AddAsync(role);
        await uow.SaveChangesAsync();

        await ReplaceRolePermissionsAsync(role.Id, input.SelectedPermissions);
        await uow.SaveChangesAsync();

        await auditService.LogAsync(AuditEventTypes.RoleCreated, AuditEntityTypes.Role, role.Id.ToString(),
            AuditDetails.Serialize(new { name = input.Name }));
    }

    public async Task UpdateTenantRoleAsync(UpdateTenantRoleInput input)
    {
        var (actorUserId, tenantId) = ResolveTenantActor();
        RoleInputGuards.Ensure(input.Name, input.Description);
        EnsureValidTenantPermissions(input.SelectedPermissions);

        var role = Guard.NotFound(
            await roleRepository.GetTenantOwnedByIdAsync(input.Id, tenantId),
            "Rol bulunamadı.",
            "TENANT_ROLE_NOT_FOUND");

        Guard.Conflict(
            role.IsSystemRole,
            "Sistem rolleri düzenlenemez.",
            "TENANT_ROLE_SYSTEM_EDIT_FORBIDDEN");

        Guard.InvalidField(
            await roleRepository.AnyAsync(r =>
                r.TenantId == tenantId &&
                r.Name == input.Name &&
                r.Id != input.Id &&
                !r.IsDeleted),
            nameof(input.Name),
            $"'{input.Name}' adında bir rol zaten mevcut.",
            "TENANT_ROLE_NAME_CONFLICT");

        role.Name = input.Name;
        role.Description = input.Description;
        role.UpdatedBy = actorUserId;
        role.UpdatedAt = clock.Now;

        await ReplaceRolePermissionsAsync(role.Id, input.SelectedPermissions);

        var affectedUserIds = await userRoleRepository.GetUserIdsByRoleIdAsync(input.Id);
        await uow.SaveChangesAsync();
        permissionCacheInvalidator.InvalidateManyAfterCommit(affectedUserIds);
        await securityService.UpdateStampForRoleUsersAsync(input.Id);
        await auditService.LogAsync(AuditEventTypes.RoleUpdated, AuditEntityTypes.Role, input.Id.ToString(),
            AuditDetails.Serialize(new { name = role.Name }));
    }

    public async Task DeleteTenantRoleAsync(DeleteTenantRoleInput input)
    {
        var (_, tenantId) = ResolveTenantActor();
        var role = Guard.NotFound(
            await roleRepository.GetTenantOwnedByIdAsync(input.Id, tenantId),
            "Rol bulunamadı.",
            "TENANT_ROLE_NOT_FOUND");

        Guard.Conflict(
            role.IsSystemRole,
            "Sistem rolleri silinemez.",
            "TENANT_ROLE_SYSTEM_DELETE_FORBIDDEN");

        await tenantUserService.EnsureTenantManagerExistsAsync(
            new EnsureTenantManagerExistsInput(
                tenantId,
                ExcludedRoleId: input.Id));

        Guard.Conflict(
            await userRoleRepository.HasAnyUsersInRoleAsync(input.Id),
            "Bu role atanmış kullanıcı var. Önce kullanıcıların rolünü değiştirin.",
            "TENANT_ROLE_HAS_USERS");

        await roleRepository.DeleteAsync(input.Id);
        await uow.SaveChangesAsync();
        await auditService.LogAsync(AuditEventTypes.RoleDeleted, AuditEntityTypes.Role, input.Id.ToString(),
            AuditDetails.Serialize(new { name = role.Name }));
    }

    private static void EnsureValidTenantPermissions(IReadOnlyCollection<string> permissions)
        => Guard.InvalidField(
            permissions.Any(permission => !PermissionCatalog.TenantAll.Contains(permission)),
            "SelectedPermissions",
            "Geçersiz izin seçimi.",
            "TENANT_ROLE_INVALID_PERMISSION");

    private async Task ReplaceRolePermissionsAsync(
        int roleId,
        IReadOnlyCollection<string> permissions)
    {
        var existing = await rolePermissionRepository.GetForRoleAsync(roleId);
        await rolePermissionRepository.RemoveRangeAsync(existing);

        var replacements = permissions
            .Distinct()
            .Select(permission => new RolePermission
            {
                RoleId = roleId,
                Permission = permission
            });
        await rolePermissionRepository.AddRangeAsync(replacements);
    }

    public async Task<int?> GetGlobalTenantManagerRoleIdAsync()
    {
        var role = await roleRepository.GetAsync(item =>
            item.TenantId == null && item.Name == RoleNames.KiraciYoneticisi);

        return role?.Id;
    }

    public async Task EnsureGlobalTenantRolesAsync(EnsureGlobalTenantRolesInput input)
    {
        var now = clock.Now;

        var kiraciYonetici = await roleRepository.GetAsync(r => r.TenantId == null && r.Name == RoleNames.KiraciYoneticisi);
        if (kiraciYonetici == null)
        {
            kiraciYonetici = new Role
            {
                Name = RoleNames.KiraciYoneticisi,
                Scope = RoleScope.Tenant,
                TenantId = null,
                IsSystemRole = true,
                IsActive = true,
                CreatedBy = input.CreatedBy,
                CreatedAt = now
            };
            await roleRepository.AddAsync(kiraciYonetici);
            await uow.SaveChangesAsync();
        }

        var mevcutKY = await rolePermissionRepository.GetForRoleAsync(kiraciYonetici.Id);
        await rolePermissionRepository.RemoveRangeAsync(mevcutKY);

        var toAdd = PermissionCatalog.TenantAll.Select(perm => new RolePermission { RoleId = kiraciYonetici.Id, Permission = perm });
        await rolePermissionRepository.AddRangeAsync(toAdd);

        var affectedUserIds = await userRoleRepository.GetUserIdsByRoleIdAsync(kiraciYonetici.Id);
        await uow.SaveChangesAsync();
        permissionCacheInvalidator.InvalidateManyAfterCommit(affectedUserIds);
    }
}
