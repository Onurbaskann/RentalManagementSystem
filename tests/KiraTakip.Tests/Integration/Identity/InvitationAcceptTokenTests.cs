using KiraTakip.Auditing;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Invitation;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Tests.Integration.SecurityLifecycle;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Tests.Integration.Identity;

[Collection("Database collection")]
public sealed class InvitationAcceptTokenTests(DatabaseFixture fixture) : IAsyncLifetime, IDisposable
{
    private const string Password = "Test1234!aA";
    private static readonly TimeSpan BlockedProbe = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan CompletionLimit = TimeSpan.FromSeconds(30);

    private readonly LifecycleTrash _trash = new();
    private readonly string _suffix = LifecycleData.NewSuffix();
    private readonly LifecycleHost _host = LifecycleHost.Create(fixture);

    public Task InitializeAsync() => _trash.MarkAsync(fixture);
    public Task DisposeAsync() => _trash.CleanupAsync(fixture);
    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Validate_ExpiredPending_CommitsExpiredAndRejects()
    {
        var (invitation, token) = await AddInvitationAsync("get-expired", expired: true);

        using var scope = _host.NewScope();
        var result = await Service(scope).ValidateAsync(new ValidateInvitationInput(token));

        Assert.False(result.Success);
        Assert.Equal(InvitationTokenFailure.Expired, result.Failure);
        Assert.Equal(InvitationStatus.Expired, await StatusAsync(invitation.Id));
    }

    [Fact]
    public async Task Validate_BlankToken_ReturnsMissingTokenWithoutLookup()
    {
        using var scope = _host.NewScope();
        var result = await Service(scope).ValidateAsync(new ValidateInvitationInput("  "));

        Assert.Equal(InvitationTokenFailure.MissingToken, result.Failure);
    }

    [Fact]
    public async Task Accept_ExpiredPending_CommitsExpiredAndCreatesNoUser()
    {
        var (invitation, token) = await AddInvitationAsync("post-expired", expired: true);

        using var scope = _host.NewScope();
        var result = await Service(scope).AcceptAsync(new AcceptInput(token, "Süresi Dolmuş", Password, Password));

        Assert.Equal(InvitationTokenFailure.Expired, result.Failure);
        Assert.Equal(InvitationStatus.Expired, await StatusAsync(invitation.Id));
        Assert.False(await UserExistsAsync(invitation.Email));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Farkli1234!aA")]
    public async Task Accept_PasswordConfirmMismatch_OnExpiredPending_WritesNothing(string passwordConfirm)
    {
        var (invitation, token) = await AddInvitationAsync("confirm", expired: true);

        using var scope = _host.NewScope();
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => Service(scope)
            .AcceptAsync(new AcceptInput(token, "Teyit Hatası", Password, passwordConfirm)));

        Assert.Equal("PasswordConfirm", exception.Field);
        Assert.Equal("Şifreler eşleşmiyor.", exception.Message);
        Assert.Equal(InvitationStatus.Pending, await StatusAsync(invitation.Id));
        Assert.False(await UserExistsAsync(invitation.Email));
    }

    [Fact]
    public async Task Accept_TwoScopesSameToken_SingleUserSingleAuditAndSecondRejected()
    {
        var (invitation, token) = await AddInvitationAsync("double", expired: false);

        using var first = _host.NewScope();
        using var second = _host.NewScope();
        var results = await Task.WhenAll(
            Task.Run(() => Service(first).AcceptAsync(new AcceptInput(token, "Çift Kabul", Password, Password))),
            Task.Run(() => Service(second).AcceptAsync(new AcceptInput(token, "Çift Kabul", Password, Password))))
            .WaitAsync(CompletionLimit);

        Assert.Single(results, result => result.Success);
        Assert.Single(results, result => result.Failure == InvitationTokenFailure.AlreadyAccepted);

        await using var verify = fixture.CreateContext();
        Assert.Equal(1, await verify.Users.CountAsync(user => user.Email == invitation.Email));
        var stored = await verify.Davetiyeler.IgnoreQueryFilters().SingleAsync(row => row.Id == invitation.Id);
        Assert.Equal(InvitationStatus.Accepted, stored.Status);
        Assert.Equal(1, await verify.AuditLogs.CountAsync(audit => audit.EventType == AuditEventTypes.InviteAccepted
            && audit.EntityId == invitation.Id.ToString()));
    }

    [Fact]
    public async Task Accept_BlockedByCancelInProgress_SeesCommittedCancellation()
    {
        var (invitation, token) = await AddInvitationAsync("cancel-race", expired: false);

        using var cancelScope = _host.NewScope();
        var cancelContext = cancelScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var cancelTransaction = await cancelContext.Database.BeginTransactionAsync();
        await Service(cancelScope).CancelAsync(new CancelInvitationInput(invitation.Id));

        using var acceptScope = _host.NewScope();
        var accept = Task.Run(() => Service(acceptScope)
            .AcceptAsync(new AcceptInput(token, "Yarış Kabul", Password, Password)));
        await Task.Delay(BlockedProbe);
        Assert.False(accept.IsCompleted);

        await cancelTransaction.CommitAsync();
        var result = await accept.WaitAsync(CompletionLimit);

        Assert.Equal(InvitationTokenFailure.Cancelled, result.Failure);
        Assert.Equal(InvitationStatus.Cancelled, await StatusAsync(invitation.Id));
        Assert.False(await UserExistsAsync(invitation.Email));
    }

    [Fact]
    public async Task Cancel_AfterAccept_IsRejected()
    {
        var (invitation, token) = await AddInvitationAsync("accept-first", expired: false);

        using (var acceptScope = _host.NewScope())
        {
            var result = await Service(acceptScope).AcceptAsync(new AcceptInput(token, "Önce Kabul", Password, Password));
            Assert.True(result.Success, result.Error);
        }

        using var cancelScope = _host.NewScope();
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(
            () => Service(cancelScope).CancelAsync(new CancelInvitationInput(invitation.Id)));
        Assert.Equal(ErrorType.Conflict, exception.ErrorType);
        Assert.Equal(InvitationStatus.Accepted, await StatusAsync(invitation.Id));
    }

    [Fact]
    public async Task Validate_OldTokenWaitingOnLock_DoesNotExpireRenewedInvitation()
    {
        var (invitation, oldToken) = await AddInvitationAsync("stale-token", expired: true);

        using var renewScope = _host.NewScope();
        var renewContext = renewScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var renewTransaction = await renewContext.Database.BeginTransactionAsync();
        await renewScope.ServiceProvider.GetRequiredService<IInvitationRepository>()
            .AcquireMutationLockAsync(invitation.Id);

        using var validateScope = _host.NewScope();
        var validate = Task.Run(() => Service(validateScope).ValidateAsync(new ValidateInvitationInput(oldToken)));
        await Task.Delay(BlockedProbe);
        Assert.False(validate.IsCompleted);

        var renewed = TokenService(renewScope).Generate(invitation.Id.ToString(), "invite", TimeSpan.FromDays(2));
        Assert.NotEqual(oldToken, renewed.RawToken);
        var row = await renewContext.Davetiyeler.IgnoreQueryFilters().SingleAsync(item => item.Id == invitation.Id);
        row.TokenHash = renewed.TokenHash;
        row.ExpiresAt = TestBusinessClock.Create().ToBusinessTime(renewed.ExpiresAt);
        await renewContext.SaveChangesAsync();
        await renewTransaction.CommitAsync();

        var result = await validate.WaitAsync(CompletionLimit);

        Assert.Equal(InvitationTokenFailure.Invalid, result.Failure);
        await using var verify = fixture.CreateContext();
        var stored = await verify.Davetiyeler.IgnoreQueryFilters().SingleAsync(item => item.Id == invitation.Id);
        Assert.Equal(InvitationStatus.Pending, stored.Status);
        Assert.Equal(renewed.TokenHash, stored.TokenHash);
    }

    private static IInvitationService Service(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IInvitationService>();

    private static ISecureTokenService TokenService(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ISecureTokenService>();

    private async Task<(Invitation Invitation, string Token)> AddInvitationAsync(string label, bool expired)
    {
        var inviter = await LifecycleData.AddUserAsync(fixture, _trash, _suffix, $"{label}-inviter", true);
        var role = await LifecycleData.AddInternalRoleAsync(fixture, _trash, $"{_suffix}{label}");
        var email = $"accept-{label}-{_suffix}@lifecycle.test";
        _trash.UserEmails.Add(email);

        await using var context = fixture.CreateContext();
        var invitation = new Invitation
        {
            Email = email,
            FullName = "Davet Edilen",
            UserType = UserType.Internal,
            RoleId = role.Id,
            InvitedByUserId = inviter.Id,
            HasAccessToAllSpaces = true,
            Status = InvitationStatus.Pending,
            TokenHash = $"pending-{Guid.NewGuid():N}",
            ExpiresAt = TestBusinessClock.Create().Now.AddDays(1)
        };
        context.Davetiyeler.Add(invitation);
        await context.SaveChangesAsync();
        _trash.InvitationIds.Add(invitation.Id);

        using var scope = _host.NewScope();
        var token = TokenService(scope).Generate(invitation.Id.ToString(), "invite", TimeSpan.FromDays(1));
        invitation.TokenHash = token.TokenHash;
        invitation.ExpiresAt = expired
            ? TestBusinessClock.Create().Now.AddDays(-1)
            : TestBusinessClock.Create().ToBusinessTime(token.ExpiresAt);
        await context.SaveChangesAsync();
        return (invitation, token.RawToken);
    }

    private async Task<InvitationStatus> StatusAsync(int invitationId)
    {
        await using var context = fixture.CreateContext();
        return await context.Davetiyeler.IgnoreQueryFilters()
            .Where(row => row.Id == invitationId)
            .Select(row => row.Status)
            .SingleAsync();
    }

    private async Task<bool> UserExistsAsync(string email)
    {
        await using var context = fixture.CreateContext();
        return await context.Users.AnyAsync(user => user.Email == email);
    }
}
