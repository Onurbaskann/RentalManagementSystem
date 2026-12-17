using KiraTakip.Auditing;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Identity;
using KiraTakip.Models.Dtos.PasswordReset;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Tests.Integration.SecurityLifecycle;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KiraTakip.Tests.Integration.Identity;

[Collection("Database collection")]
public sealed class PasswordResetTokenTests(DatabaseFixture fixture) : IAsyncLifetime, IDisposable
{
    private const string NewPassword = "Yeni1234!aA";
    private static readonly TimeSpan CompletionLimit = TimeSpan.FromSeconds(30);

    private readonly LifecycleTrash _trash = new();
    private readonly List<int> _requestIds = [];
    private readonly string _suffix = LifecycleData.NewSuffix();
    private LifecycleHost? _host;
    private LifecycleHost Host => _host ??= LifecycleHost.Create(fixture);

    public Task InitializeAsync() => _trash.MarkAsync(fixture);

    public async Task DisposeAsync()
    {
        await using (var context = fixture.CreateContext())
        {
            var ids = _requestIds.Select(id => id.ToString()).ToList();
            await context.AuditLogs
                .Where(audit => audit.EntityType == AuditEntityTypes.PasswordResetRequest
                    && audit.EntityId != null && ids.Contains(audit.EntityId))
                .ExecuteDeleteAsync();
            await context.Set<PasswordResetRequest>().IgnoreQueryFilters()
                .Where(request => _requestIds.Contains(request.Id))
                .ExecuteDeleteAsync();
        }

        await _trash.CleanupAsync(fixture);
    }

    public void Dispose() => _host?.Dispose();

    [Fact]
    public async Task Validate_ExpiredPending_CommitsExpiredAndRejects()
    {
        var (request, token, _) = await AddRequestAsync("get-expired", expired: true);

        using var scope = Host.NewScope();
        var result = await Service(scope).ValidateAsync(new ValidatePasswordResetInput(token));

        Assert.Equal(PasswordResetTokenFailure.Expired, result.Failure);
        Assert.Equal(PasswordResetStatus.Expired, await StatusAsync(request.Id));
    }

    [Fact]
    public async Task Validate_BlankToken_ReturnsMissingToken()
    {
        using var scope = Host.NewScope();
        var result = await Service(scope).ValidateAsync(new ValidatePasswordResetInput(""));

        Assert.Equal(PasswordResetTokenFailure.MissingToken, result.Failure);
    }

    [Fact]
    public async Task Reset_ExpiredPending_CommitsExpiredAndKeepsPassword()
    {
        var (request, token, user) = await AddRequestAsync("post-expired", expired: true);
        var originalHash = await PasswordHashAsync(user.Id);

        using var scope = Host.NewScope();
        var result = await Service(scope).ResetPasswordAsync(new ResetPasswordInput(token, NewPassword, NewPassword));

        Assert.Equal(ResetPasswordOutcome.TokenRejected, result.Outcome);
        Assert.Equal(PasswordResetTokenFailure.Expired, result.TokenFailure);
        Assert.Equal(PasswordResetStatus.Expired, await StatusAsync(request.Id));
        Assert.Equal(originalHash, await PasswordHashAsync(user.Id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Farkli1234!aA")]
    public async Task Reset_PasswordConfirmMismatch_OnExpiredPending_WritesNothing(string passwordConfirm)
    {
        var (request, token, user) = await AddRequestAsync("confirm", expired: true);
        var originalHash = await PasswordHashAsync(user.Id);

        using var scope = Host.NewScope();
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => Service(scope)
            .ResetPasswordAsync(new ResetPasswordInput(token, NewPassword, passwordConfirm)));

        Assert.Equal("PasswordConfirm", exception.Field);
        Assert.Equal("Şifreler eşleşmiyor.", exception.Message);
        Assert.Equal(PasswordResetStatus.Pending, await StatusAsync(request.Id));
        Assert.Equal(originalHash, await PasswordHashAsync(user.Id));
    }

    [Fact]
    public async Task Reset_Valid_ConsumesTokenChangesPasswordAndAuditsOnce()
    {
        var (request, token, user) = await AddRequestAsync("valid", expired: false);
        var originalHash = await PasswordHashAsync(user.Id);

        using (var scope = Host.NewScope())
        {
            var result = await Service(scope).ResetPasswordAsync(new ResetPasswordInput(token, NewPassword, NewPassword));
            Assert.True(result.Success, result.Error);
        }

        Assert.Equal(PasswordResetStatus.Used, await StatusAsync(request.Id));
        Assert.NotEqual(originalHash, await PasswordHashAsync(user.Id));
        Assert.Equal(1, await CompletedAuditCountAsync(request.Id));

        using var again = Host.NewScope();
        var second = await Service(again).ValidateAsync(new ValidatePasswordResetInput(token));
        Assert.Equal(PasswordResetTokenFailure.Used, second.Failure);
    }

    [Fact]
    public async Task Reset_TwoScopesSameToken_SingleWinnerSingleAudit()
    {
        var (request, token, _) = await AddRequestAsync("double", expired: false);

        using var first = Host.NewScope();
        using var second = Host.NewScope();
        var results = await Task.WhenAll(
            Task.Run(() => Service(first).ResetPasswordAsync(new ResetPasswordInput(token, NewPassword, NewPassword))),
            Task.Run(() => Service(second).ResetPasswordAsync(new ResetPasswordInput(token, NewPassword, NewPassword))))
            .WaitAsync(CompletionLimit);

        Assert.Single(results, result => result.Success);
        Assert.Single(results, result => result.TokenFailure == PasswordResetTokenFailure.Used);
        Assert.Equal(PasswordResetStatus.Used, await StatusAsync(request.Id));
        Assert.Equal(1, await CompletedAuditCountAsync(request.Id));
    }

    [Fact]
    public async Task Reset_IdentityRejectsPassword_LeavesTokenUsable()
    {
        var (request, token, user) = await AddRequestAsync("weak", expired: false);
        var originalHash = await PasswordHashAsync(user.Id);

        using var scope = Host.NewScope();
        var result = await Service(scope).ResetPasswordAsync(new ResetPasswordInput(token, "a", "a"));

        Assert.Equal(ResetPasswordOutcome.PasswordRejected, result.Outcome);
        Assert.Equal(PasswordResetStatus.Pending, await StatusAsync(request.Id));
        Assert.Equal(originalHash, await PasswordHashAsync(user.Id));
        Assert.Equal(0, await CompletedAuditCountAsync(request.Id));
    }

    [Fact]
    public async Task Reset_SecurityStampFails_RollsBackPasswordAndToken()
    {
        _host = LifecycleHost.Create(fixture, services => services.Replace(
            ServiceDescriptor.Scoped<IApplicationUserManager>(provider => new FailingStampUserManager(
                new ApplicationUserManagerAdapter(provider.GetRequiredService<UserManager<ApplicationUser>>())))));
        var (request, token, user) = await AddRequestAsync("stamp", expired: false);
        var originalHash = await PasswordHashAsync(user.Id);

        using var scope = Host.NewScope();
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => Service(scope)
            .ResetPasswordAsync(new ResetPasswordInput(token, NewPassword, NewPassword)));
        Assert.Equal("Oturum güvenlik damgası yenilenemedi.", exception.Message);

        Assert.Equal(PasswordResetStatus.Pending, await StatusAsync(request.Id));
        Assert.Equal(originalHash, await PasswordHashAsync(user.Id));
        Assert.Equal(0, await CompletedAuditCountAsync(request.Id));
    }

    private static IPasswordResetService Service(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IPasswordResetService>();

    private async Task<(PasswordResetRequest Request, string Token, ApplicationUser User)> AddRequestAsync(string label, bool expired)
    {
        var user = await LifecycleData.AddUserAsync(fixture, _trash, _suffix, $"reset-{label}", true);

        await using var context = fixture.CreateContext();
        var request = new PasswordResetRequest
        {
            UserId = user.Id,
            TokenHash = $"pending-{Guid.NewGuid():N}",
            ExpiresAt = TestBusinessClock.Create().Now.AddHours(1),
            Status = PasswordResetStatus.Pending
        };
        context.Set<PasswordResetRequest>().Add(request);
        await context.SaveChangesAsync();
        _requestIds.Add(request.Id);

        using var scope = Host.NewScope();
        var token = scope.ServiceProvider.GetRequiredService<ISecureTokenService>()
            .Generate(request.Id.ToString(), "password-reset", TimeSpan.FromHours(1));
        request.TokenHash = token.TokenHash;
        request.ExpiresAt = expired
            ? TestBusinessClock.Create().Now.AddHours(-1)
            : TestBusinessClock.Create().ToBusinessTime(token.ExpiresAt);
        await context.SaveChangesAsync();
        return (request, token.RawToken, user);
    }

    private async Task<PasswordResetStatus> StatusAsync(int requestId)
    {
        await using var context = fixture.CreateContext();
        return await context.Set<PasswordResetRequest>().IgnoreQueryFilters()
            .Where(request => request.Id == requestId)
            .Select(request => request.Status)
            .SingleAsync();
    }

    private async Task<string?> PasswordHashAsync(string userId)
    {
        await using var context = fixture.CreateContext();
        return await context.Users.Where(user => user.Id == userId).Select(user => user.PasswordHash).SingleAsync();
    }

    private async Task<int> CompletedAuditCountAsync(int requestId)
    {
        await using var context = fixture.CreateContext();
        var id = requestId.ToString();
        return await context.AuditLogs.CountAsync(audit => audit.EventType == AuditEventTypes.UserPasswordResetCompleted
            && audit.EntityId == id);
    }

    private sealed class FailingStampUserManager(IApplicationUserManager inner) : IApplicationUserManager
    {
        public Task<ApplicationUser?> FindByIdAsync(string userId) => inner.FindByIdAsync(userId);
        public Task<ApplicationUser?> FindByEmailAsync(string email) => inner.FindByEmailAsync(email);
        public string NormalizeEmail(string email) => inner.NormalizeEmail(email);
        public Task<AppIdentityResult> CreateAsync(ApplicationUser user, string? password = null) => inner.CreateAsync(user, password);
        public Task<AppIdentityResult> UpdateAsync(ApplicationUser user) => inner.UpdateAsync(user);
        public Task<AppIdentityResult> UpdateSecurityStampAsync(ApplicationUser user)
            => Task.FromResult(AppIdentityResult.Failed("stamp-failure"));
        public Task<string> GeneratePasswordResetTokenAsync(ApplicationUser user) => inner.GeneratePasswordResetTokenAsync(user);
        public Task<AppIdentityResult> ResetPasswordAsync(ApplicationUser user, string token, string newPassword)
            => inner.ResetPasswordAsync(user, token, newPassword);
    }
}
