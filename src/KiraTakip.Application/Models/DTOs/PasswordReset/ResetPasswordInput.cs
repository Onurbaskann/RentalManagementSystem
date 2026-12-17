namespace KiraTakip.Models.Dtos.PasswordReset;

public record ResetPasswordInput(string Token, string NewPassword, string PasswordConfirm);
