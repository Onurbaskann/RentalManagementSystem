using KiraTakip.Common;
using KiraTakip.Data;
using KiraTakip.Models.Dtos.Invitation;
using KiraTakip.Models.Dtos.PasswordReset;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Settings;
using KiraTakip.Repositories.Identity;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Notifications;
using KiraTakip.Services.Interfaces.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class TokenExpiryBusinessTimeTests : IDisposable
{
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(2);

    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly IBusinessClock _clock = TestBusinessClock.Create();
    private readonly SecureTokenService _tokenService = new(Options.Create(new SecureTokenSettings
    {
        Secret = "SuperSecretCryptographicallySecureKeyOfLengthAtLeast32Bytes"
    }));
    private readonly CapturingRenderer _renderer = new();

    public TokenExpiryBusinessTimeTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    [Fact]
    public async Task PasswordReset_Request_StoresBusinessTimeExpiryAndTokenIsImmediatelyValid()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var user = new ApplicationUser
        {
            Id = $"reset-{suffix}",
            UserName = $"reset-{suffix}@example.com",
            Email = $"reset-{suffix}@example.com",
            UserType = UserType.Internal,
            IsActive = true,
            SecurityStamp = Guid.NewGuid().ToString()
        };
        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        var service = new PasswordResetService(
            new PasswordResetRequestRepository(_context),
            new UnitOfWork(_context),
            _tokenService,
            new NoOpMailService(),
            _renderer,
            new FakeRequestContext(),
            new NoOpAuditService(),
            new TestApplicationUserManager(_context),
            NullLogger<PasswordResetService>.Instance,
            _clock);

        await service.RequestAsync(new RequestInput(user.Email!, "127.0.0.1"));

        var stored = await _context.Set<PasswordResetRequest>().SingleAsync(r => r.UserId == user.Id);
        Assert.InRange(stored.ExpiresAt, _clock.Now.AddHours(1) - Tolerance, _clock.Now.AddHours(1) + Tolerance);

        var check = await service.ValidateAsync(new ValidatePasswordResetInput(_renderer.ExtractToken()));
        Assert.True(check.Success, check.Error);
    }

    [Fact]
    public async Task Invitation_Send_StoresBusinessTimeExpiryAndTokenIsImmediatelyValid()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var inviter = new ApplicationUser
        {
            Id = $"inviter-{suffix}",
            UserName = $"inviter-{suffix}@example.com",
            Email = $"inviter-{suffix}@example.com",
            UserType = UserType.Internal,
            SecurityStamp = Guid.NewGuid().ToString()
        };
        var role = new Role { Name = $"InviteRole-{suffix}", Scope = RoleScope.Internal, IsActive = true };
        _context.Users.Add(inviter);
        _context.Roller.Add(role);
        await _context.SaveChangesAsync();

        var policy = new TestOperationalPolicyProvider();
        var service = new InvitationService(
            new InvitationRepository(_context),
            new RoleRepository(_context),
            new UserPermissionScopeRepository(_context),
            new UnitOfWork(_context),
            _tokenService,
            new NoOpMailService(),
            _renderer,
            new FakeRequestContext(),
            new NoOpAuditService(),
            new TestApplicationUserManager(_context),
            null!,
            new NoOpPermissionScopeCache(),
            policy,
            NullLogger<InvitationService>.Instance,
            _clock,
            new DummyCurrentUserContext());

        var invitation = await service.SendAsync(new SendInvitationInput(
            $"invitee-{suffix}@example.com", "Invitee", role.Id, inviter.Id));

        var expected = _clock.Now.AddDays(policy.Current.InvitationValidityDays);
        Assert.InRange(invitation.ExpiresAt, expected - Tolerance, expected + Tolerance);

        var check = await service.ValidateAsync(new ValidateInvitationInput(_renderer.ExtractToken()));
        Assert.True(check.Success, check.Error);
    }

    private sealed class NoOpMailService : IMailService
    {
        public Task SendAsync(string toAddress, string toName, string subject, string htmlBody, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class FakeRequestContext : IRequestContext
    {
        public string? UserId => null;
        public string? IpAddress => null;
        public string? UserAgent => null;
        public string? BaseUrl => "http://localhost";
    }

    private sealed class CapturingRenderer : IRazorViewToStringRenderer
    {
        private string? _link;

        public Task<string> RenderAsync<TModel>(string viewName, TModel model)
        {
            _link = model switch
            {
                SifreSifirlamaMailModel reset => reset.SifirlaLink,
                InvitationMailModel invitation => invitation.InvitationLink,
                _ => _link
            };
            return Task.FromResult(string.Empty);
        }

        public string ExtractToken()
            => Uri.UnescapeDataString(_link![(_link.IndexOf("token=", StringComparison.Ordinal) + "token=".Length)..]);
    }
}
