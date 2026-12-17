namespace KiraTakip.Models.Dtos.PasswordReset;

public sealed record ValidatePasswordResetInput(string Token);

public enum PasswordResetTokenFailure
{
    MissingToken,
    Invalid,
    Used,
    Cancelled,
    Expired
}

public sealed record PasswordResetTokenCheckResult(PasswordResetTokenFailure? Failure, string? Error)
{
    public bool Success => Failure is null;

    public static PasswordResetTokenCheckResult Valid() => new(null, null);

    public static PasswordResetTokenCheckResult Rejected(PasswordResetTokenFailure failure, string error) => new(failure, error);
}

public enum ResetPasswordOutcome
{
    Succeeded,
    TokenRejected,
    PasswordRejected
}

public sealed record ResetPasswordResult(
    ResetPasswordOutcome Outcome,
    PasswordResetTokenFailure? TokenFailure,
    string? Error)
{
    public bool Success => Outcome == ResetPasswordOutcome.Succeeded;

    public static ResetPasswordResult Succeeded() => new(ResetPasswordOutcome.Succeeded, null, null);

    public static ResetPasswordResult TokenRejected(PasswordResetTokenFailure failure, string error)
        => new(ResetPasswordOutcome.TokenRejected, failure, error);

    public static ResetPasswordResult PasswordRejected(string error)
        => new(ResetPasswordOutcome.PasswordRejected, null, error);
}
