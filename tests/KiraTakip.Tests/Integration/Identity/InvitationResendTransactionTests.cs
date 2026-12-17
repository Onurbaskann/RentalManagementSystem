using KiraTakip.Auditing;
using KiraTakip.Data;
using KiraTakip.Models.Dtos.AdminUser;
using KiraTakip.Models.Dtos.TenantUser;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Notifications;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Tenants;
using KiraTakip.Tests.Integration.SecurityAccess;
using KiraTakip.Tests.Integration.SecurityLifecycle;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KiraTakip.Tests.Integration.Identity;

[Collection("Database collection")]
public sealed class InvitationResendTransactionTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const string OldHash = "previous-test-token-hash";
    private readonly LifecycleTrash _trash = new();
    private readonly string _suffix = LifecycleData.NewSuffix();

    public Task InitializeAsync() => _trash.MarkAsync(fixture);
    public Task DisposeAsync() => _trash.CleanupAsync(fixture);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Resend_UsesCallerTransactionBoundaryAndCurrentActor(bool tenantPath, bool mailFails)
    {
        var originalSender = await LifecycleData.AddUserAsync(fixture, _trash, _suffix, "original", true);
        var actor = await LifecycleData.AddUserAsync(fixture, _trash, _suffix, "resender", true);
        var role = await LifecycleData.AddInternalRoleAsync(fixture, _trash, _suffix);
        var invitation = await AddInvitationAsync(originalSender.Id, role.Id, tenantPath);
        var mail = new ProbeMail();
        using var host = LifecycleHost.Create(fixture, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IMailService>(mail));
            services.Replace(ServiceDescriptor.Singleton<IOperationalPolicyProvider>(new TestOperationalPolicyProvider()));
            services.Replace(ServiceDescriptor.Scoped<ICurrentUserContext>(_ => new AccessUserContext(actor.Id)));
        });
        using var scope = host.NewScope(actor.Id);
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        mail.OnSend = async () =>
        {
            if (tenantPath)
            {
                Assert.NotNull(context.Database.CurrentTransaction);
                var resource = $"KiraTakip.Identity.Invitation.{invitation.Id}";
                var modes = await context.Database.SqlQuery<string>($"SELECT APPLOCK_MODE('public', {resource}, 'Transaction') AS [Value]")
                    .ToListAsync();
                Assert.Equal("Exclusive", Assert.Single(modes));
            }
            else
            {
                Assert.Null(context.Database.CurrentTransaction);
                await using var reader = fixture.CreateContext();
                var stored = await reader.Davetiyeler.SingleAsync(row => row.Id == invitation.Id);
                Assert.NotEqual(OldHash, stored.TokenHash);
                Assert.Equal(InvitationStatus.Pending, stored.Status);
                Assert.Equal(actor.Id, stored.InvitedByUserId);
                Assert.False(await reader.AuditLogs.AnyAsync(a => a.EventType == AuditEventTypes.InviteResent
                    && a.EntityId == invitation.Id.ToString()));
            }

            if (mailFails)
                throw new InvalidOperationException("Test mail gönderimi başarısız.");
        };

        Task ResendAsync() => tenantPath
            ? scope.ServiceProvider.GetRequiredService<ITenantUserService>()
                .ResendInvitationAsync(new ResendTenantInvitationInput(invitation.TenantId!.Value, invitation.Id))
            : scope.ServiceProvider.GetRequiredService<IAdminUserService>()
                .ResendInvitationAsync(new ResendAdminUserInvitationInput(invitation.Id));

        if (mailFails)
            await Assert.ThrowsAsync<InvalidOperationException>(ResendAsync);
        else
            await ResendAsync();

        Assert.Equal(1, mail.Calls);
        await using var verify = fixture.CreateContext();
        var saved = await verify.Davetiyeler.SingleAsync(row => row.Id == invitation.Id);
        if (tenantPath && mailFails)
        {
            Assert.Equal(OldHash, saved.TokenHash);
            Assert.Equal(InvitationStatus.Expired, saved.Status);
            Assert.Equal(originalSender.Id, saved.InvitedByUserId);
        }
        else
        {
            Assert.NotEqual(OldHash, saved.TokenHash);
            Assert.Equal(InvitationStatus.Pending, saved.Status);
            Assert.Equal(actor.Id, saved.InvitedByUserId);
        }

        Assert.Equal(mailFails ? 0 : 1, await verify.AuditLogs.CountAsync(a => a.EventType == AuditEventTypes.InviteResent
            && a.EntityId == invitation.Id.ToString()));
    }

    private async Task<Invitation> AddInvitationAsync(string inviterId, int roleId, bool tenantPath)
    {
        await using var context = fixture.CreateContext();
        Tenant? tenant = tenantPath ? new Tenant
        {
            Name = $"Davet {_suffix}", TenantNo = $"DT-{_suffix}", TenantCategory = TestTenantCategory.New()
        } : null;
        if (tenant is not null)
        {
            context.Tenants.Add(tenant);
            await context.SaveChangesAsync();
            _trash.TenantIds.Add(tenant.Id);
        }

        var invitation = new Invitation
        {
            Email = $"resend-{_suffix}@lifecycle.test",
            RoleId = roleId,
            TenantId = tenant?.Id,
            UserType = tenantPath ? UserType.Tenant : UserType.Internal,
            InvitedByUserId = inviterId,
            Status = InvitationStatus.Expired,
            TokenHash = OldHash,
            ExpiresAt = TestBusinessClock.Create().Now.AddDays(-1)
        };
        context.Davetiyeler.Add(invitation);
        await context.SaveChangesAsync();
        _trash.InvitationIds.Add(invitation.Id);
        var lastSent = invitation.CreatedAt.AddDays(-1);
        await context.Davetiyeler.Where(row => row.Id == invitation.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.UpdatedAt, lastSent));
        return invitation;
    }

    private sealed class ProbeMail : IMailService
    {
        public Func<Task> OnSend { get; set; } = () => Task.CompletedTask;
        public int Calls { get; private set; }

        public Task SendAsync(string toAddress, string toName, string subject, string htmlBody, CancellationToken ct = default)
        {
            Calls++;
            return OnSend();
        }
    }
}
