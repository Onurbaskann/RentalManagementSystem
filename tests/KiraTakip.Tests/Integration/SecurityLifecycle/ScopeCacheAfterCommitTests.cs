using System.Text.Json;
using KiraTakip.Data;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.AdminUser;
using KiraTakip.Models.Dtos.Invitation;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Spaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KiraTakip.Tests.Integration.SecurityLifecycle;

[Collection("Database collection")]
public class ScopeCacheAfterCommitTests : IAsyncLifetime
{
    private readonly DatabaseFixture _fixture;
    private readonly LifecycleHost _host;
    private readonly LifecycleTrash _trash = new();
    private readonly string _suffix = LifecycleData.NewSuffix();
    private readonly SessionUser _sessionUser = new();

    public ScopeCacheAfterCommitTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
        _host = LifecycleHost.Create(fixture, services =>
            services.Replace(ServiceDescriptor.Singleton<ICurrentUserContext>(_sessionUser)));
    }

    private sealed class SessionUser : ICurrentUserContext
    {
        public string? UserId { get; set; }
        public UserType? UserType => Models.Enums.UserType.Internal;
        public int? TenantId => null;
        public bool IsKiraciUser => false;
    }

    public Task InitializeAsync() => _trash.MarkAsync(_fixture);

    public async Task DisposeAsync()
    {
        _host.Dispose();
        await _trash.CleanupAsync(_fixture);
    }

    private async Task<(ApplicationUser User, UserScopeDto Cached)> CachedGlobalUserAsync(string label)
    {
        var user = await LifecycleData.AddUserAsync(_fixture, _trash, _suffix, label, globalAccess: true);
        var cached = await _host.Cache.GetAsync(user.Id);
        Assert.True(cached.GlobalAccess);
        Assert.Same(cached, await _host.Cache.GetAsync(user.Id));
        return (user, cached);
    }

    [Fact]
    public async Task InvalidateAfterCommit_TwoQueuesInOuterTransaction_KeepCacheUntilCommitThenClearBoth()
    {
        var a = await CachedGlobalUserAsync("a");
        var b = await CachedGlobalUserAsync("b");
        using var scope = _host.NewScope();
        var ctx = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var invalidator = scope.ServiceProvider.GetRequiredService<IPermissionScopeCacheInvalidator>();

        await using (var tx = await ctx.Database.BeginTransactionAsync())
        {
            invalidator.InvalidateAfterCommit(a.User.Id);
            invalidator.InvalidateManyAfterCommit([b.User.Id]);

            Assert.Same(a.Cached, await _host.Cache.GetAsync(a.User.Id));
            Assert.Same(b.Cached, await _host.Cache.GetAsync(b.User.Id));
            Assert.Empty(_host.Cache.Invalidated);

            await tx.CommitAsync();
        }

        Assert.NotSame(a.Cached, await _host.Cache.GetAsync(a.User.Id));
        Assert.NotSame(b.Cached, await _host.Cache.GetAsync(b.User.Id));
        Assert.Contains(a.User.Id, _host.Cache.Invalidated);
        Assert.Contains(b.User.Id, _host.Cache.Invalidated);
    }

    [Fact]
    public async Task InvalidateAfterCommit_SyncCommit_ClearsCacheOnlyAfterCommit()
    {
        var a = await CachedGlobalUserAsync("a");
        using var scope = _host.NewScope();
        var ctx = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var invalidator = scope.ServiceProvider.GetRequiredService<IPermissionScopeCacheInvalidator>();

        using (var tx = ctx.Database.BeginTransaction())
        {
            invalidator.InvalidateAfterCommit(a.User.Id);
            Assert.Same(a.Cached, await _host.Cache.GetAsync(a.User.Id));
            tx.Commit();
        }

        Assert.NotSame(a.Cached, await _host.Cache.GetAsync(a.User.Id));
    }

    [Fact]
    public async Task InvalidateAfterCommit_AsyncRollback_LeavesCacheUntouchedAndDropsQueue()
    {
        var a = await CachedGlobalUserAsync("a");
        using var scope = _host.NewScope();
        var ctx = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var invalidator = scope.ServiceProvider.GetRequiredService<IPermissionScopeCacheInvalidator>();

        await using (var tx = await ctx.Database.BeginTransactionAsync())
        {
            invalidator.InvalidateAfterCommit(a.User.Id);
            await tx.RollbackAsync();
        }

        Assert.Same(a.Cached, await _host.Cache.GetAsync(a.User.Id));
        Assert.Empty(_host.Cache.Invalidated);

        await using (var next = await ctx.Database.BeginTransactionAsync())
            await next.CommitAsync();

        Assert.Same(a.Cached, await _host.Cache.GetAsync(a.User.Id));
        Assert.Empty(_host.Cache.Invalidated);
    }

    [Fact]
    public async Task InvalidateAfterCommit_SyncRollback_LeavesCacheUntouched()
    {
        var a = await CachedGlobalUserAsync("a");
        using var scope = _host.NewScope();
        var ctx = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var invalidator = scope.ServiceProvider.GetRequiredService<IPermissionScopeCacheInvalidator>();

        using (var tx = ctx.Database.BeginTransaction())
        {
            invalidator.InvalidateManyAfterCommit([a.User.Id]);
            tx.Rollback();
        }

        Assert.Same(a.Cached, await _host.Cache.GetAsync(a.User.Id));
        Assert.Empty(_host.Cache.Invalidated);
    }

    [Fact]
    public async Task InvalidateAfterCommit_TransactionDisposedWithoutCommit_LeavesCacheUntouched()
    {
        var a = await CachedGlobalUserAsync("a");
        using var scope = _host.NewScope();
        var ctx = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var invalidator = scope.ServiceProvider.GetRequiredService<IPermissionScopeCacheInvalidator>();

        await using (await ctx.Database.BeginTransactionAsync())
            invalidator.InvalidateAfterCommit(a.User.Id);

        Assert.Same(a.Cached, await _host.Cache.GetAsync(a.User.Id));
        Assert.Empty(_host.Cache.Invalidated);
    }

    [Fact]
    public async Task InvalidateAfterCommit_InnerJoinedCallSucceedsOrFails_KeepsOuterQueueUntilCommit()
    {
        var a = await CachedGlobalUserAsync("a");
        var b = await CachedGlobalUserAsync("b");
        using var scope = _host.NewScope();
        var ctx = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var invalidator = scope.ServiceProvider.GetRequiredService<IPermissionScopeCacheInvalidator>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        await using (var tx = await ctx.Database.BeginTransactionAsync())
        {
            invalidator.InvalidateAfterCommit(a.User.Id);

            await uow.ExecuteInTransactionAsync((Func<CancellationToken, Task>)(_ => Task.CompletedTask));
            await Assert.ThrowsAsync<InvalidOperationException>(() => uow.ExecuteInTransactionAsync(
                (Func<CancellationToken, Task>)(_ => Task.FromException(new InvalidOperationException("iç hata")))));
            Assert.NotNull(ctx.Database.CurrentTransaction);

            invalidator.InvalidateAfterCommit(b.User.Id);
            Assert.Same(a.Cached, await _host.Cache.GetAsync(a.User.Id));
            Assert.Empty(_host.Cache.Invalidated);

            await tx.CommitAsync();
        }

        Assert.NotSame(a.Cached, await _host.Cache.GetAsync(a.User.Id));
        Assert.NotSame(b.Cached, await _host.Cache.GetAsync(b.User.Id));
    }

    [Fact]
    public async Task InvalidateAfterCommit_ConcurrentRequestTransactions_ApplyOnlyOwnQueue()
    {
        var a = await CachedGlobalUserAsync("a");
        var b = await CachedGlobalUserAsync("b");
        using var scopeA = _host.NewScope();
        using var scopeB = _host.NewScope();
        var ctxA = scopeA.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var ctxB = scopeB.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        await using var txA = await ctxA.Database.BeginTransactionAsync();
        await using var txB = await ctxB.Database.BeginTransactionAsync();
        scopeA.ServiceProvider.GetRequiredService<IPermissionScopeCacheInvalidator>().InvalidateAfterCommit(a.User.Id);
        scopeB.ServiceProvider.GetRequiredService<IPermissionScopeCacheInvalidator>().InvalidateAfterCommit(b.User.Id);

        await txB.CommitAsync();
        Assert.Same(a.Cached, await _host.Cache.GetAsync(a.User.Id));
        Assert.NotSame(b.Cached, await _host.Cache.GetAsync(b.User.Id));

        await txA.RollbackAsync();
        Assert.Same(a.Cached, await _host.Cache.GetAsync(a.User.Id));
        Assert.DoesNotContain(a.User.Id, _host.Cache.Invalidated);
    }

    [Fact]
    public async Task InvalidateAfterCommit_OutsideTransaction_AppliesImmediately()
    {
        var a = await CachedGlobalUserAsync("a");
        var b = await CachedGlobalUserAsync("b");
        using var scope = _host.NewScope();
        var invalidator = scope.ServiceProvider.GetRequiredService<IPermissionScopeCacheInvalidator>();

        invalidator.InvalidateAfterCommit(a.User.Id);
        invalidator.InvalidateManyAfterCommit([b.User.Id]);

        Assert.NotSame(a.Cached, await _host.Cache.GetAsync(a.User.Id));
        Assert.NotSame(b.Cached, await _host.Cache.GetAsync(b.User.Id));
        Assert.Contains(a.User.Id, _host.Cache.Invalidated);
        Assert.Contains(b.User.Id, _host.Cache.Invalidated);
    }

    [Fact]
    public async Task InvalidateAll_DropsEveryCachedUserAndIsRecorded()
    {
        var a = await CachedGlobalUserAsync("a");
        var b = await CachedGlobalUserAsync("b");

        _host.Cache.InvalidateAll();

        Assert.NotSame(a.Cached, await _host.Cache.GetAsync(a.User.Id));
        Assert.NotSame(b.Cached, await _host.Cache.GetAsync(b.User.Id));
        Assert.Equal(1, _host.Cache.InvalidateAllCount);
    }

    [Fact]
    public async Task AdminUserUpdate_ScopeEdit_InvalidatesTargetOnlyAfterCommit()
    {
        var actor = await LifecycleData.AddUserAsync(_fixture, _trash, _suffix, "actor", globalAccess: true);
        var role = await LifecycleData.AddInternalRoleAsync(_fixture, _trash, _suffix);
        var space = await LifecycleData.AddRootSpaceAsync(_fixture, _trash, $"Admin Kapsam Alanı {_suffix}");
        var target = await CachedGlobalUserAsync("target");

        _sessionUser.UserId = actor.Id;
        using var scope = _host.NewScope(actor.Id);
        var ctx = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var admin = scope.ServiceProvider.GetRequiredService<IAdminUserService>();

        await using (var tx = await ctx.Database.BeginTransactionAsync())
        {
            await admin.UpdateAsync(new UpdateAdminUserInput(
                target.User.Id, "Güncel Ad", role.Id, false, [space.Id]));

            Assert.DoesNotContain(target.User.Id, _host.Cache.Invalidated);
            Assert.Same(target.Cached, await _host.Cache.GetAsync(target.User.Id));

            await tx.CommitAsync();
        }

        Assert.Contains(target.User.Id, _host.Cache.Invalidated);
        var fresh = await _host.Cache.GetAsync(target.User.Id);
        Assert.NotSame(target.Cached, fresh);
        Assert.False(fresh.GlobalAccess);
        Assert.Contains(space.Path, fresh.SpaceRootPaths);
    }

    [Fact]
    public async Task InvitationAccept_NewUser_InvalidatesAfterCommit()
    {
        var actor = await LifecycleData.AddUserAsync(_fixture, _trash, _suffix, "inviter", globalAccess: true);
        var role = await LifecycleData.AddInternalRoleAsync(_fixture, _trash, _suffix);
        var space = await LifecycleData.AddRootSpaceAsync(_fixture, _trash, $"Davet Kapsam Alanı {_suffix}");
        var email = $"davet-{_suffix}@lifecycle.test";
        _trash.UserEmails.Add(email);

        int invitationId;
        string rawToken;
        await using (var seed = _fixture.CreateContext())
        {
            var invitation = new Invitation
            {
                Email = email,
                FullName = "Davet Edilen",
                UserType = UserType.Internal,
                RoleId = role.Id,
                TokenHash = "lifecycle-test",
                ExpiresAt = DateTime.UtcNow.AddDays(1),
                Status = InvitationStatus.Pending,
                InvitedByUserId = actor.Id,
                HasAccessToAllSpaces = false,
                SpaceIds = JsonSerializer.Serialize(new[] { space.Id })
            };
            seed.Davetiyeler.Add(invitation);
            await seed.SaveChangesAsync();
            invitationId = invitation.Id;
            _trash.InvitationIds.Add(invitationId);

            using var tokenScope = _host.NewScope();
            var token = tokenScope.ServiceProvider.GetRequiredService<ISecureTokenService>()
                .Generate(invitationId.ToString(), "invite", TimeSpan.FromDays(1));
            invitation.TokenHash = token.TokenHash;
            invitation.ExpiresAt = TestBusinessClock.Create().ToBusinessTime(token.ExpiresAt);
            await seed.SaveChangesAsync();
            rawToken = token.RawToken;
        }

        using var scope = _host.NewScope();
        var ctx = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<IInvitationService>();

        string createdUserId;
        await using (var tx = await ctx.Database.BeginTransactionAsync())
        {
            var result = await service.AcceptAsync(new AcceptInput(rawToken, "Davet Kabul", "Test1234!aA", "Test1234!aA"));
            Assert.True(result.Success, result.Error);
            createdUserId = result.UserId!;
            _trash.UserIds.Add(createdUserId);

            Assert.DoesNotContain(createdUserId, _host.Cache.Invalidated);

            await tx.CommitAsync();
        }

        Assert.Contains(createdUserId, _host.Cache.Invalidated);
        var fresh = await _host.Cache.GetAsync(createdUserId);
        Assert.False(fresh.GlobalAccess);
        Assert.Contains(space.Path, fresh.SpaceRootPaths);
    }

    [Fact]
    public async Task SpaceDelete_LeafWithAssignedUser_InvalidatesAssigneeAfterCommit()
    {
        var actor = await LifecycleData.AddUserAsync(_fixture, _trash, _suffix, "actor", globalAccess: true);
        var member = await LifecycleData.AddUserAsync(_fixture, _trash, _suffix, "member", globalAccess: false);
        var space = await LifecycleData.AddRootSpaceAsync(_fixture, _trash, $"Silinecek Alan {_suffix}");
        await using (var seed = _fixture.CreateContext())
        {
            var scopeRow = new UserPermissionScope
            {
                UserId = member.Id,
                ScopeType = ScopeType.Space,
                ScopeId = space.Id
            };
            seed.KullaniciYetkiKapsamlari.Add(scopeRow);
            await seed.SaveChangesAsync();
            _trash.ScopeIds.Add(scopeRow.Id);
        }

        var cached = await _host.Cache.GetAsync(member.Id);
        Assert.False(cached.GlobalAccess);
        Assert.Contains(space.Path, cached.SpaceRootPaths);

        using var scope = _host.NewScope(actor.Id);
        var ctx = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var spaces = scope.ServiceProvider.GetRequiredService<ISpaceService>();

        await using (var tx = await ctx.Database.BeginTransactionAsync())
        {
            await spaces.DeleteAsync(new DeleteSpaceInput(space.Id));

            Assert.DoesNotContain(member.Id, _host.Cache.Invalidated);
            Assert.Same(cached, await _host.Cache.GetAsync(member.Id));

            await tx.CommitAsync();
        }

        Assert.Contains(member.Id, _host.Cache.Invalidated);
        Assert.NotSame(cached, await _host.Cache.GetAsync(member.Id));
    }
}
