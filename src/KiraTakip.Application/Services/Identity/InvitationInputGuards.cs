using KiraTakip.Domain.Common;
using KiraTakip.Domain.Identity;
using KiraTakip.Infrastructure.Exceptions;

namespace KiraTakip.Services.Identity;

internal static class InvitationInputGuards
{
    public static void EnsureSend(string? email, string? fullName)
    {
        Guard.InvalidField(
            !FieldRules.IsRequired(email),
            "Email",
            "E-posta zorunludur.",
            "Invitation.EmailRequired");
        Guard.InvalidField(
            !InvitationInputRules.IsEmailWithinLimit(email),
            "Email",
            $"E-posta en fazla {InvitationInputRules.EmailMaxLength} karakter olabilir.",
            "Invitation.EmailTooLong");
        Guard.InvalidField(
            !InvitationInputRules.IsEmailFormat(email),
            "Email",
            "Geçerli bir e-posta adresi giriniz.",
            "Invitation.EmailInvalid");
        Guard.InvalidField(
            !InvitationInputRules.IsFullNameWithinLimit(fullName),
            "FullName",
            $"Ad soyad en fazla {InvitationInputRules.FullNameMaxLength} karakter olabilir.",
            "Invitation.FullNameTooLong");
    }

    public static void EnsureAccept(string? fullName)
    {
        Guard.InvalidField(
            !FieldRules.IsRequired(fullName),
            "FullName",
            "Ad soyad zorunludur.",
            "Invitation.FullNameRequired");
        Guard.InvalidField(
            !InvitationInputRules.IsFullNameWithinLimit(fullName),
            "FullName",
            $"Ad soyad en fazla {InvitationInputRules.FullNameMaxLength} karakter olabilir.",
            "Invitation.FullNameTooLong");
    }
}
