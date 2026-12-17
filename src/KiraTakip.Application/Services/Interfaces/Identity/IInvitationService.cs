using KiraTakip.Models.Dtos.Invitation;
using KiraTakip.Models.Entities;

namespace KiraTakip.Services.Interfaces.Identity;

public interface IInvitationService
{
    Task<Invitation> SendAsync(SendInvitationInput input, CancellationToken ct = default);
    Task<InvitationTokenCheckResult> ValidateAsync(ValidateInvitationInput input, CancellationToken ct = default);
    Task<AcceptInvitationResult> AcceptAsync(AcceptInput input, CancellationToken ct = default);
    Task CancelAsync(CancelInvitationInput input, CancellationToken ct = default);
    Task ResendAsync(ResendInvitationInput input, CancellationToken ct = default);
    Task<List<Invitation>> GetPendingAsync(CancellationToken ct = default);
}
