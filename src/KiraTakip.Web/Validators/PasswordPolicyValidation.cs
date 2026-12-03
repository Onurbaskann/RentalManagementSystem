using KiraTakip.Domain.Identity;
using KiraTakip.Infrastructure.Validation;

namespace KiraTakip.Web.Validators;

internal static class PasswordPolicyValidation
{
    public static void AddViolations(List<ValidationError> errors, string? password, string field)
    {
        foreach (var message in PasswordInputRules.Violations(password))
            errors.Add(new ValidationError(message, field));
    }
}
