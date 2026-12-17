namespace KiraTakip.Models.Dtos.Role;

public record GetRoleByIdInput(int Id);

public record CreateRoleInput(string Name, string? Description, string CreatedBy);

public record UpdateRoleInput(int Id, string Name, string? Description, string UpdatedBy);

public record DeleteRoleInput(int Id, string DeletedBy);

public record GetRolePermissionsInput(int RoleId);

public record SetRolePermissionsInput(int RoleId, IEnumerable<string> Permissions, string UpdatedBy);

public record GetTenantRoleForEditInput(int Id);

public record CreateTenantRoleInput(
    string Name,
    string? Description,
    IReadOnlyCollection<string> SelectedPermissions);

public record UpdateTenantRoleInput(
    int Id,
    string Name,
    string? Description,
    IReadOnlyCollection<string> SelectedPermissions);

public record DeleteTenantRoleInput(int Id);

public record TenantRoleEditDto(
    int Id,
    string Name,
    string? Description,
    List<string> SelectedPermissions);

public record EnsureGlobalTenantRolesInput(string CreatedBy);

public record RoleListItemDto(
    int Id,
    string Name,
    string? Description,
    bool IsSystemRole,
    bool IsActive,
    int UserCount,
    int PermissionCount
);
