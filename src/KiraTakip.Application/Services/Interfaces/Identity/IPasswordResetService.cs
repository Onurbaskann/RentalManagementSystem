using KiraTakip.Models.Dtos.PasswordReset;
using KiraTakip.Models.Entities;

namespace KiraTakip.Services.Interfaces.Identity;

public interface IPasswordResetService
{
    Task<bool> RequestAsync(RequestInput input, CancellationToken ct = default);
    Task<PasswordResetTokenCheckResult> ValidateAsync(ValidatePasswordResetInput input, CancellationToken ct = default);
    Task<ResetPasswordResult> ResetPasswordAsync(ResetPasswordInput input, CancellationToken ct = default);
}
