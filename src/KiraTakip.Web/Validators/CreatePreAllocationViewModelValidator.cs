using KiraTakip.Domain.Common;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public sealed class CreatePreAllocationViewModelValidator : IValidator<CreatePreAllocationViewModel>
{
    public ValidationResult Validate(CreatePreAllocationViewModel input)
    {
        var errors = new List<ValidationError>();
        if (input.SpaceId <= 0)
            errors.Add(new ValidationError("Alan seçilmelidir.", nameof(input.SpaceId)));
        if (input.TenantId <= 0)
            errors.Add(new ValidationError("Kiracı seçilmelidir.", nameof(input.TenantId)));
        if (!FieldRules.IsDateProvided(input.StartDate))
            errors.Add(new ValidationError("Başlangıç tarihi zorunludur.", nameof(input.StartDate)));
        if (!FieldRules.IsDateProvided(input.EndDate))
            errors.Add(new ValidationError("Bitiş tarihi zorunludur.", nameof(input.EndDate)));
        if (input.HoldUntil is null)
            errors.Add(new ValidationError("Tutma süresi zorunludur.", nameof(input.HoldUntil)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
