using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class RegenerateLeaseViewModelValidator : IValidator<RegenerateLeaseViewModel>
{
    public ValidationResult Validate(RegenerateLeaseViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.StartDate == default)
            errors.Add(new ValidationError("Başlangıç tarihi zorunludur.", nameof(input.StartDate)));

        LeaseRateDecisionValidation.AddErrors(input.RateDecisions, errors);

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}

public class GetLeaseExtensionPreviewViewModelValidator : IValidator<GetLeaseExtensionPreviewViewModel>
{
    public ValidationResult Validate(GetLeaseExtensionPreviewViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.LeaseId <= 0)
            errors.Add(new ValidationError("Geçerli bir sözleşme seçilmelidir.", nameof(input.LeaseId)));
        if (input.NewEndDate == default)
            errors.Add(new ValidationError("Yeni bitiş tarihi zorunludur.", nameof(input.NewEndDate)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}

public class GetLeaseGroupExtensionPreviewViewModelValidator : IValidator<GetLeaseGroupExtensionPreviewViewModel>
{
    public ValidationResult Validate(GetLeaseGroupExtensionPreviewViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.GroupId <= 0)
            errors.Add(new ValidationError("Sözleşme grubu bulunamadı.", nameof(input.GroupId)));
        if (input.NewEndDate == default)
            errors.Add(new ValidationError("Yeni bitiş tarihi zorunludur.", nameof(input.NewEndDate)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}

public class GetRegenerationPreviewViewModelValidator : IValidator<GetRegenerationPreviewViewModel>
{
    public ValidationResult Validate(GetRegenerationPreviewViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.LeaseId <= 0)
            errors.Add(new ValidationError("Geçerli bir sözleşme seçilmelidir.", nameof(input.LeaseId)));
        if (input.StartDate == default)
            errors.Add(new ValidationError("Başlangıç tarihi zorunludur.", nameof(input.StartDate)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
