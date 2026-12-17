using System.Security.Claims;
using KiraTakip.Data;
using KiraTakip.Models.Dtos.Invitation;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Identity;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Spaces;
using KiraTakip.Services.Tenants;
using KiraTakip.Tests.Integration.Security;
using KiraTakip.Tests.Integration.Spaces;
using KiraTakip.Web.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace KiraTakip.Tests.Integration.SecurityAccess;

internal sealed class AccessUserContext(string? userId = "access-actor", int? tenantId = null) : ICurrentUserContext
{
    public string? UserId => userId;
    public UserType? UserType => tenantId.HasValue ? Models.Enums.UserType.Tenant : Models.Enums.UserType.Internal;
    public int? TenantId => tenantId;
    public bool IsKiraciUser => tenantId.HasValue;
    public bool IsSuperAdmin => false;
}

internal sealed class AccessPermissionService(params string[] granted) : ICurrentUserPermissionService
{
    private readonly HashSet<string> _granted = new(granted, StringComparer.Ordinal);

    public Task<bool> HasPermissionAsync(string? permission, CancellationToken cancellationToken = default)
        => Task.FromResult(permission != null && _granted.Contains(permission));

    public Task<bool> HasModuleAccessAsync(string? module, CancellationToken cancellationToken = default)
        => Task.FromResult(module != null && _granted.Contains(module));

    public Task<bool> HasPermissionAsync(ClaimsPrincipal? user, string? permission, CancellationToken cancellationToken = default)
        => HasPermissionAsync(permission, cancellationToken);

    public Task<bool> HasModuleAccessAsync(ClaimsPrincipal? user, string? module, CancellationToken cancellationToken = default)
        => HasModuleAccessAsync(module, cancellationToken);
}

internal sealed class RecordingInvitationService : IInvitationService
{
    public List<SendInvitationInput> Sent { get; } = [];
    public List<int> Cancelled { get; } = [];
    public List<int> Resent { get; } = [];

    public Task<Invitation> SendAsync(SendInvitationInput input, CancellationToken ct = default)
    {
        Sent.Add(input);
        return Task.FromResult(new Invitation { Email = input.Email });
    }

    public Task<InvitationTokenCheckResult> ValidateAsync(ValidateInvitationInput input, CancellationToken ct = default)
        => throw new NotSupportedException();

    public Task<AcceptInvitationResult> AcceptAsync(AcceptInput input, CancellationToken ct = default)
        => throw new NotSupportedException();

    public Task CancelAsync(CancelInvitationInput input, CancellationToken ct = default)
    {
        Cancelled.Add(input.InvitationId);
        return Task.CompletedTask;
    }

    public Task ResendAsync(ResendInvitationInput input, CancellationToken ct = default)
    {
        Resent.Add(input.InvitationId);
        return Task.CompletedTask;
    }

    public Task<List<Invitation>> GetPendingAsync(CancellationToken ct = default) => Task.FromResult(new List<Invitation>());
}

internal sealed class AccessUserRoleService : IUserRoleService
{
    public Task<IList<string>> GetUserRolesAsync(string userId) => Task.FromResult<IList<string>>([]);
    public Task<bool> IsInRoleAsync(string userId, string roleName) => Task.FromResult(false);
    public Task AddRoleByNameAsync(string userId, string roleName, string? atayanUserId = null) => Task.CompletedTask;
    public Task RemoveRoleByNameAsync(string userId, string roleName) => Task.CompletedTask;
    public Task RemoveAllRolesAsync(string userId) => Task.CompletedTask;
    public Task<IList<ApplicationUser>> GetUsersInRoleAsync(string roleName) => Task.FromResult<IList<ApplicationUser>>([]);
    public Task<IList<string>> GetUserPermissionsFromRolesAsync(string userId) => Task.FromResult<IList<string>>([]);

    public Task AddRoleByRolIdAsync(
        string userId,
        int rolId,
        string? atayanUserId = null,
        RoleAssignmentOperation operation = RoleAssignmentOperation.UserEdit)
        => Task.CompletedTask;
}

internal sealed class AccessPermissionStore : IPermissionService
{
    public Task<IList<string>> GetUserPermissionsAsync(string userId) => Task.FromResult<IList<string>>([]);
    public Task<bool> HasPermissionAsync(string userId, string permission) => Task.FromResult(false);
    public Task SetUserPermissionsAsync(string userId, IEnumerable<string> permissions) => Task.CompletedTask;
}

internal static class AccessServices
{
    public static DocumentService Documents(
        ApplicationDbContext ctx,
        PermissionScopeContext scope,
        ICurrentUserContext user,
        params string[] permissions)
        => new(
            new DocumentRepository(ctx),
            new DocumentContentRepository(ctx),
            new DocumentTypeRepository(ctx),
            new TenantRepository(ctx, TestBusinessClock.Create()),
            new LeaseRepository(ctx, TestBusinessClock.Create()),
            new PaymentAllocationRepository(ctx),
            new DocumentAccessPolicy(new AccessPermissionService(permissions), user),
            scope,
            user,
            new UnitOfWork(ctx), TestBusinessClock.Create());

    public static AdminUserService Admin(
        ApplicationDbContext ctx,
        PermissionScopeContext scope,
        RecordingInvitationService invitations,
        ICurrentUserContext? user = null)
        => new(
            new ApplicationUserRepository(ctx),
            new RoleRepository(ctx),
            new InvitationRepository(ctx),
            new UserRoleRepository(ctx),
            new UserPermissionScopeRepository(ctx),
            new UnitOfWork(ctx),
            new TestApplicationUserManager(ctx),
            new SpaceTestServices(ctx, scope).Spaces,
            new AccessPermissionStore(),
            new AccessUserRoleService(),
            invitations,
            new NoOpAuditService(),
            new NoOpPermissionScopeCache(),
            scope,
            new SpaceScopeService(new SpaceRepository(ctx, TestBusinessClock.Create())),
            user ?? new AccessUserContext());

    public static TenantUserService TenantUsers(
        ApplicationDbContext ctx,
        PermissionScopeContext scope,
        ICurrentUserContext user,
        RecordingInvitationService invitations,
        ICurrentUserPermissions? permissions = null)
        => new(
            new ApplicationUserRepository(ctx),
            new InvitationRepository(ctx),
            new TenantRepository(ctx, TestBusinessClock.Create()),
            new RoleRepository(ctx),
            new UserRoleRepository(ctx),
            new LeaseRepository(ctx, TestBusinessClock.Create()),
            new ReservationRepository(ctx),
            new UserPermissionScopeRepository(ctx),
            new TestApplicationUserManager(ctx),
            invitations,
            new NoOpAuditService(),
            new NoOpUserSecurityService(),
            new NoOpPermissionScopeCache(),
            new NoOpUserPermissionCacheInvalidator(),
            new UnitOfWork(ctx),
            scope,
            user,
            permissions ?? new TestCurrentUserPermissions(),
            new SpaceRepository(ctx, TestBusinessClock.Create()),
            new SpaceScopeService(new SpaceRepository(ctx, TestBusinessClock.Create())),
            NullLogger<TenantUserService>.Instance, TestBusinessClock.Create());
}

internal static class AccessSeed
{
    private static string Suffix() => Guid.NewGuid().ToString("N")[..8];

    public static async Task<Tenant> AddTenantAsync(ApplicationDbContext ctx, string label)
    {
        var suffix = Suffix();
        var tenant = new Tenant
        {
            TenantCategory = TestTenantCategory.New(),
            TenantNo = $"AC{label}-{suffix}",
            Name = $"Erişim Kiracı {label} {suffix}"
        };
        ctx.Tenants.Add(tenant);
        await ctx.SaveChangesAsync();
        return tenant;
    }

    public static async Task<Lease> AddLeaseAsync(
        ApplicationDbContext ctx,
        Tenant tenant,
        LeaseStatus status,
        params Space[] spaces)
    {
        var lease = new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = status,
            Areas = spaces
                .Select(space => new LeaseArea { SpaceId = space.Id, RentedArea = 10m, SnapshotPath = space.Path })
                .ToList()
        };
        ctx.Leases.Add(lease);
        await ctx.SaveChangesAsync();
        return lease;
    }

    public static async Task SetLeaseCreatorAsync(ApplicationDbContext ctx, int leaseId, string userId)
        => await ctx.Leases.Where(lease => lease.Id == leaseId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(lease => lease.CreatedBy, userId));

    public static async Task AddReservationAsync(
        ApplicationDbContext ctx,
        ScopeMatrix matrix,
        Tenant tenant,
        Space space)
    {
        ctx.Reservations.Add(new Reservation
        {
            ReservationNo = $"TEST-{Guid.NewGuid():N}"[..20],
            SpaceId = space.Id,
            ChargeTypeId = matrix.ChargeType.Id,
            TenantId = tenant.Id,
            StartDate = new DateTime(2026, 11, 1, 9, 0, 0),
            EndDate = new DateTime(2026, 11, 1, 10, 0, 0),
            TotalDurationMinutes = 60,
            Status = ReservationStatus.PendingApproval,
            Title = "Yalnız rezervasyonlu"
        });
        await ctx.SaveChangesAsync();
    }

    public static async Task<Role> AddRoleAsync(ApplicationDbContext ctx, RoleScope scope, int? tenantId)
    {
        var role = new Role
        {
            Name = $"Erişim Rolü {Suffix()}",
            Scope = scope,
            TenantId = tenantId,
            IsActive = true
        };
        ctx.Roller.Add(role);
        await ctx.SaveChangesAsync();
        return role;
    }

    public static async Task<ApplicationUser> AddUserAsync(
        ApplicationDbContext ctx,
        int? tenantId,
        bool allSpaces,
        bool isActive,
        Role? role,
        params int[] spaceIds)
    {
        var suffix = Suffix();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(),
            UserName = $"acc-{suffix}@test.local",
            NormalizedUserName = $"ACC-{suffix}@TEST.LOCAL",
            Email = $"acc-{suffix}@test.local",
            NormalizedEmail = $"ACC-{suffix}@TEST.LOCAL",
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString(),
            AdSoyad = $"Erişim Kullanıcı {suffix}",
            UserType = tenantId.HasValue ? UserType.Tenant : UserType.Internal,
            TenantId = tenantId,
            HasAccessToAllSpaces = allSpaces,
            IsActive = isActive
        };
        ctx.Users.Add(user);
        foreach (var spaceId in spaceIds)
            ctx.KullaniciYetkiKapsamlari.Add(new UserPermissionScope
            {
                UserId = user.Id,
                ScopeType = ScopeType.Space,
                ScopeId = spaceId
            });
        if (role != null)
            ctx.UserRoller.Add(new UserRole { UserId = user.Id, RoleId = role.Id });
        await ctx.SaveChangesAsync();
        return user;
    }

    public static async Task<Invitation> AddInvitationAsync(
        ApplicationDbContext ctx,
        string invitedByUserId,
        Role role,
        int? tenantId,
        bool allSpaces,
        params int[] spaceIds)
    {
        var invitation = new Invitation
        {
            Email = $"inv-{Suffix()}@test.local",
            FullName = "Erişim Daveti",
            UserType = tenantId.HasValue ? UserType.Tenant : UserType.Internal,
            TenantId = tenantId,
            RoleId = role.Id,
            TokenHash = Guid.NewGuid().ToString("N"),
            ExpiresAt = DateTime.UtcNow.AddDays(3),
            Status = InvitationStatus.Pending,
            InvitedByUserId = invitedByUserId,
            HasAccessToAllSpaces = allSpaces,
            SpaceIds = allSpaces || spaceIds.Length == 0 ? null : System.Text.Json.JsonSerializer.Serialize(spaceIds)
        };
        ctx.Davetiyeler.Add(invitation);
        await ctx.SaveChangesAsync();
        return invitation;
    }

    public static async Task<DocumentType> AddDocumentTypeAsync(ApplicationDbContext ctx, DocumentOwnerType owner)
    {
        var suffix = Suffix();
        var type = new DocumentType
        {
            Code = $"AC_{suffix}",
            Name = $"Erişim Belge Türü {suffix}",
            TargetEntity = owner,
            AllowedExtensions = "pdf",
            MaxSizeMb = 1,
            Required = false
        };
        ctx.DocumentTypes.Add(type);
        await ctx.SaveChangesAsync();
        return type;
    }

    public static async Task<Document> AddDocumentAsync(
        ApplicationDbContext ctx,
        DocumentType type,
        DocumentOwnerType owner,
        int ownerId)
    {
        var document = new Document
        {
            DocumentTypeId = type.Id,
            OwnerType = owner,
            OwnerId = ownerId,
            FileName = $"{Suffix()}.pdf",
            MimeType = "application/pdf",
            FileSize = 3,
            Content = new DocumentContent { Content = [1, 2, 3] }
        };
        ctx.Belgeler.Add(document);
        await ctx.SaveChangesAsync();
        return document;
    }

    public static Task<int> DocumentCountAsync(ApplicationDbContext ctx, DocumentOwnerType owner, int ownerId)
        => ctx.Belgeler.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(document => document.OwnerType == owner && document.OwnerId == ownerId);

    public static Task<bool> IsDocumentDeletedAsync(ApplicationDbContext ctx, int documentId)
        => ctx.Belgeler.IgnoreQueryFilters().AsNoTracking()
            .Where(document => document.Id == documentId)
            .Select(document => document.IsDeleted)
            .SingleAsync();

    public static async Task<Space> AddInactiveChildAsync(ApplicationDbContext ctx, Space parent)
    {
        var child = await SpaceTestSeed.AddChildAsync(ctx, parent, $"Pasif Alan {Suffix()}");
        child.IsActive = false;
        await ctx.SaveChangesAsync();
        return child;
    }
}
