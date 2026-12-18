using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Data;
using KiraTakip.Auditing;
using KiraTakip.Domain.Identity;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos.Invitation;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Auditing;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Notifications;
using KiraTakip.Common;
using KiraTakip.Services.Interfaces.Payments;
using Microsoft.Extensions.Logging;

namespace KiraTakip.Services.Identity;

public class InvitationService(
    IInvitationRepository invitationRepository,
    IRoleRepository roleRepository,
    IUserPermissionScopeRepository scopeRepository,
    IUnitOfWork unitOfWork,
    ISecureTokenService tokenService,
    IMailService mailService,
    IRazorViewToStringRenderer renderer,
    IRequestContext requestContext,
    IAuditService auditService,
    IApplicationUserManager userManager,
    IUserRoleService userRoleService,
    IPermissionScopeCacheInvalidator permissionScopeCache,
    IOperationalPolicyProvider operationalPolicyProvider,
    ILogger<InvitationService> logger,
    IBusinessClock clock,
    ICurrentUserContext currentUser) : IInvitationService
{
    private const string Purpose = "invite";
    private const string InvalidLinkMessage = "Davet linki geçersiz.";
    private const string PasswordConfirmMismatchMessage = "Şifreler eşleşmiyor.";

    public async Task<Invitation> SendAsync(SendInvitationInput input, CancellationToken ct = default)
    {
        InvitationInputGuards.EnsureSend(input.Email, input.FullName);

        var ttl = GetTtl();
        var userType = input.TenantId.HasValue ? UserType.Tenant : UserType.Internal;
        var invitation = new Invitation
        {
            Email = input.Email.Trim().ToLowerInvariant(),
            FullName = input.FullName,
            RoleId = input.RoleId,
            InvitedByUserId = input.InvitedByUserId,
            UserType = userType,
            TenantId = input.TenantId,
            HasAccessToAllSpaces = input.HasAccessToAllSpaces,
            SpaceIds = (input.SpaceIds != null && input.SpaceIds.Any())
                ? System.Text.Json.JsonSerializer.Serialize(input.SpaceIds)
                : null,
            ExpiresAt = clock.Now.Add(ttl),
            Status = InvitationStatus.Pending,
        };

        var tokenResult = await unitOfWork.ExecuteInTransactionAsync(async transactionCt =>
        {
            await invitationRepository.AddAsync(invitation);
            await unitOfWork.SaveChangesAsync(transactionCt);

            var generatedToken = tokenService.Generate(invitation.Id.ToString(), Purpose, ttl);
            invitation.TokenHash = generatedToken.TokenHash;
            invitation.ExpiresAt = clock.ToBusinessTime(generatedToken.ExpiresAt);
            await unitOfWork.SaveChangesAsync(transactionCt);
            return generatedToken;
        }, ct);

        await SendEmailAsync(invitation, tokenResult.RawToken, ct);

        await auditService.LogAsync(AuditEventTypes.InviteSent, AuditEntityTypes.Invitation, invitation.Id.ToString(),
            AuditDetails.Serialize(new { email = input.Email }));
        return invitation;
    }

    [Transactional]
    public async Task<InvitationTokenCheckResult> ValidateAsync(ValidateInvitationInput input, CancellationToken ct = default)
    {
        var resolution = await ResolveForMutationAsync(input.Token, ct);
        return resolution.Invitation is { } invitation
            ? InvitationTokenCheckResult.Valid(new InvitationPreview(invitation.Email, invitation.FullName))
            : InvitationTokenCheckResult.Rejected(resolution.Failure!.Value, resolution.Error!);
    }

    [Transactional]
    public async Task<AcceptInvitationResult> AcceptAsync(AcceptInput input, CancellationToken ct = default)
    {
        InvitationInputGuards.EnsureAccept(input.FullName);
        Guard.InvalidField(
            !string.Equals(input.PasswordConfirm, input.Password, StringComparison.Ordinal),
            nameof(input.PasswordConfirm),
            PasswordConfirmMismatchMessage,
            "Invitation.PasswordConfirmMismatch");

        var resolution = await ResolveForMutationAsync(input.Token, ct);
        if (resolution.Invitation is not { } invitation)
            return AcceptInvitationResult.Rejected(resolution.Failure!.Value, resolution.Error!);

        var role = Guard.NotFound(
            await roleRepository.GetAsync(r => r.Id == invitation.RoleId && !r.IsDeleted && r.IsActive),
            "Davetiyedeki rol sistemde bulunamadı veya pasif.");

        var expectedScope = invitation.UserType == UserType.Internal ? RoleScope.Internal : RoleScope.Tenant;
        Guard.InvalidField(
            role.Scope != expectedScope,
            nameof(invitation.RoleId),
            "Davetiyedeki rol kapsamı kullanıcı tipiyle uyumsuz.");

        if (invitation.TenantId.HasValue && role.TenantId.HasValue)
        {
            Guard.InvalidField(
                role.TenantId.Value != invitation.TenantId.Value,
                nameof(invitation.RoleId),
                "Davetiyedeki rol kiracı ile uyumsuz.");
        }
        else if (!invitation.TenantId.HasValue && role.TenantId.HasValue)
        {
            Guard.InvalidField(
                true,
                nameof(invitation.RoleId),
                "İç kullanıcıya kiracıya özel rol atanamaz.");
        }

        var user = new ApplicationUser
        {
            UserName = invitation.Email,
            Email = invitation.Email,
            AdSoyad = input.FullName,
            EmailConfirmed = true,
            UserType = invitation.UserType,
            TenantId = invitation.TenantId,
            HasAccessToAllSpaces = invitation.HasAccessToAllSpaces,
            IsActive = true,
        };

        var result = await userManager.CreateAsync(user, input.Password);
        Guard.Against(!result.Succeeded, string.Join("; ", result.Errors));

        await userRoleService.AddRoleByRolIdAsync(
            user.Id,
            invitation.RoleId,
            invitation.InvitedByUserId,
            RoleAssignmentOperation.Invitation);

        var scopes = new List<UserPermissionScope>();
        if (!invitation.HasAccessToAllSpaces && invitation.SpaceIds != null)
        {
            var ids = System.Text.Json.JsonSerializer.Deserialize<List<int>>(invitation.SpaceIds) ?? [];
            foreach (var spaceId in ids.Distinct())
            {
                scopes.Add(new UserPermissionScope
                {
                    UserId = user.Id,
                    ScopeType = ScopeType.Space,
                    ScopeId = spaceId,
                });
            }
        }

        if (scopes.Count > 0)
        {
            await scopeRepository.AddRangeAsync(scopes, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }

        invitation.Status = InvitationStatus.Accepted;
        invitation.AcceptedAt = clock.Now;
        invitation.CreatedUserId = user.Id;
        await unitOfWork.SaveChangesAsync(ct);
        permissionScopeCache.InvalidateAfterCommit(user.Id);

        await auditService.LogAsync(AuditEventTypes.InviteAccepted, AuditEntityTypes.Invitation, invitation.Id.ToString(),
            AuditDetails.Serialize(new { userId = user.Id }));
        return AcceptInvitationResult.Accepted(user.Id, user.UserType);
    }

    private async Task<TokenResolution> ResolveForMutationAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            return TokenResolution.Rejected(InvitationTokenFailure.MissingToken, InvalidLinkMessage);

        var hash = tokenService.ComputeHash(token);
        var invitationId = await invitationRepository.GetIdByTokenHashIgnoringFiltersAsync(hash, ct);
        if (invitationId is null)
            return TokenResolution.Rejected(InvitationTokenFailure.Invalid, InvalidLinkMessage);

        await invitationRepository.AcquireMutationLockAsync(invitationId.Value, ct);
        var invitation = await invitationRepository.GetFreshForMutationAsync(invitationId.Value, ignoreQueryFilters: true, ct);
        if (invitation is null || !string.Equals(invitation.TokenHash, hash, StringComparison.Ordinal))
            return TokenResolution.Rejected(InvitationTokenFailure.Invalid, InvalidLinkMessage);

        var validationResult = InvitationLifecyclePolicy.Validate(invitation.Status, invitation.ExpiresAt, clock.Now);
        if (validationResult == InvitationValidationResult.Cancelled)
            return TokenResolution.Rejected(InvitationTokenFailure.Cancelled, "Bu davet iptal edilmiş.");

        if (validationResult == InvitationValidationResult.Accepted)
            return TokenResolution.Rejected(InvitationTokenFailure.AlreadyAccepted, "Bu davet daha önce kullanılmış.");

        if (validationResult == InvitationValidationResult.Expired)
        {
            invitation.Status = InvitationStatus.Expired;
            await unitOfWork.SaveChangesAsync(ct);
            return TokenResolution.Rejected(InvitationTokenFailure.Expired, "Davet linkinin süresi dolmuş. Yeni davet talep edin.");
        }

        if (!tokenService.TryValidate(token, invitation.Id.ToString(), Purpose, out var reason))
            return TokenResolution.Rejected(InvitationTokenFailure.Invalid, reason ?? "Token doğrulanamadı.");

        return new TokenResolution(invitation, null, null);
    }

    private sealed record TokenResolution(Invitation? Invitation, InvitationTokenFailure? Failure, string? Error)
    {
        public static TokenResolution Rejected(InvitationTokenFailure failure, string error) => new(null, failure, error);
    }

    [Transactional]
    public async Task CancelAsync(CancelInvitationInput input, CancellationToken ct = default)
    {
        var invitationId = input.InvitationId;
        await invitationRepository.AcquireMutationLockAsync(invitationId, ct);
        var invitation = Guard.NotFound(
            await invitationRepository.GetFreshForMutationAsync(invitationId, ignoreQueryFilters: false, ct),
            "Davetiye bulunamadı.");

        Guard.Conflict(
            !InvitationLifecyclePolicy.CanCancel(invitation.Status),
            "Yalnızca beklemedeki davetler iptal edilebilir.");

        invitation.Status = InvitationStatus.Cancelled;

        await unitOfWork.SaveChangesAsync(ct);
        await auditService.LogAsync(AuditEventTypes.InviteCancelled, AuditEntityTypes.Invitation, invitationId.ToString());
    }

    public async Task ResendAsync(ResendInvitationInput input, CancellationToken ct = default)
    {
        var invitedByUserId = currentUser.UserId;
        Guard.Forbidden(string.IsNullOrWhiteSpace(invitedByUserId), "Davet gönderen kullanıcı belirlenemedi.");

        var (invitation, rawToken) = await unitOfWork.ExecuteInTransactionAsync(
            transactionCt => RenewTokenAsync(input.InvitationId, invitedByUserId!, transactionCt), ct);

        await SendEmailAsync(invitation, rawToken, ct);
        await auditService.LogAsync(AuditEventTypes.InviteResent, AuditEntityTypes.Invitation, invitation.Id.ToString(),
            AuditDetails.Serialize(new { email = invitation.Email }));
    }

    private async Task<(Invitation Invitation, string RawToken)> RenewTokenAsync(
        int invitationId, string invitedByUserId, CancellationToken ct)
    {
        await invitationRepository.AcquireMutationLockAsync(invitationId, ct);
        var invitation = Guard.NotFound(
            await invitationRepository.GetFreshForMutationAsync(invitationId, ignoreQueryFilters: false, ct),
            "Davetiye bulunamadı.");

        var resendEligibility = InvitationLifecyclePolicy.CheckResendEligibility(invitation.Status);
        Guard.Conflict(
            resendEligibility == InvitationResendEligibility.Accepted,
            "Kabul edilmiş davetler yeniden gönderilemez.");

        Guard.Conflict(
            resendEligibility == InvitationResendEligibility.Cancelled,
            "İptal edilmiş davetler yeniden gönderilemez.");

        var lastSentAt = invitation.UpdatedAt ?? invitation.CreatedAt;
        var cooldownResult = InvitationLifecyclePolicy.CheckResendCooldown(
            lastSentAt,
            operationalPolicyProvider.Current.InvitationResendCooldownMinutes,
            clock.Now);
        Guard.Conflict(
            cooldownResult.IsOnCooldown,
            $"Bu davet en son {lastSentAt:HH:mm} itibarıyla gönderildi. Yeniden göndermek için {cooldownResult.RemainingMinutes} dakika beklemeniz gerekiyor.");

        var tokenResult = tokenService.Generate(invitation.Id.ToString(), Purpose, GetTtl());

        invitation.TokenHash = tokenResult.TokenHash;
        invitation.ExpiresAt = clock.ToBusinessTime(tokenResult.ExpiresAt);
        invitation.Status = InvitationStatus.Pending;
        invitation.InvitedByUserId = invitedByUserId;

        await unitOfWork.SaveChangesAsync(ct);

        return (invitation, tokenResult.RawToken);
    }

    public async Task<List<Invitation>> GetPendingAsync(CancellationToken ct = default)
        => await invitationRepository.GetPendingInternalAsync(ct);

    private async Task SendEmailAsync(Invitation invitation, string rawToken, CancellationToken ct)
    {
        var baseUrl = !string.IsNullOrWhiteSpace(requestContext.BaseUrl)
            ? requestContext.BaseUrl
            : "http://localhost:5031";

        var link = $"{baseUrl}/Account/Invite?token={Uri.EscapeDataString(rawToken)}";

        var model = new InvitationMailModel
        {
            FullName = invitation.FullName ?? invitation.Email,
            InvitationLink = link,
            ExpiresAt = invitation.ExpiresAt
        };

        string html;
        try
        {
            html = await renderer.RenderAsync("/Views/Shared/EmailTemplates/Invitation.cshtml", model);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Davet mail template render hatası");
            throw;
        }

        await mailService.SendAsync(invitation.Email, invitation.FullName ?? invitation.Email, "UniMulkTakip — Hesap Davetiyeniz", html, ct);
    }

    private TimeSpan GetTtl()
        => TimeSpan.FromDays(operationalPolicyProvider.Current.InvitationValidityDays);
}

public class InvitationMailModel
{
    public string FullName { get; set; } = string.Empty;
    public string InvitationLink { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}
