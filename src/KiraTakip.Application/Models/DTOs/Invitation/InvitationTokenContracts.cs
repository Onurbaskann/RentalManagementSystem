using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Invitation;

public sealed record ValidateInvitationInput(string Token);

public enum InvitationTokenFailure
{
    MissingToken,
    Invalid,
    Cancelled,
    AlreadyAccepted,
    Expired
}

public sealed record InvitationPreview(string Email, string? FullName);

public sealed record InvitationTokenCheckResult(
    InvitationTokenFailure? Failure,
    string? Error,
    InvitationPreview? Preview)
{
    public bool Success => Failure is null;

    public static InvitationTokenCheckResult Valid(InvitationPreview preview) => new(null, null, preview);

    public static InvitationTokenCheckResult Rejected(InvitationTokenFailure failure, string error) => new(failure, error, null);
}

public sealed record AcceptInvitationResult(
    InvitationTokenFailure? Failure,
    string? Error,
    string? UserId,
    UserType? UserType)
{
    public bool Success => Failure is null;

    public static AcceptInvitationResult Accepted(string userId, UserType userType) => new(null, null, userId, userType);

    public static AcceptInvitationResult Rejected(InvitationTokenFailure failure, string error) => new(failure, error, null, null);
}
