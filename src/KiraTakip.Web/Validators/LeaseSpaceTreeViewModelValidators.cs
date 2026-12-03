using KiraTakip.Domain.Leases;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public sealed class GetLeaseSpaceTreeViewModelValidator : IValidator<GetLeaseSpaceTreeViewModel>
{
    public ValidationResult Validate(GetLeaseSpaceTreeViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.RootId <= 0)
            errors.Add(new ValidationError("Geçerli bir kök alan seçilmelidir.", nameof(input.RootId)));
        if (!LeaseInputRules.IsStartDateProvided(input.StartDate))
            errors.Add(new ValidationError("Başlangıç tarihi zorunludur.", nameof(input.StartDate)));
        if (input.EndDate == default || input.EndDate <= input.StartDate)
            errors.Add(new ValidationError("Bitiş tarihi başlangıç tarihinden büyük olmalıdır.", nameof(input.EndDate)));
        if (input.TenantId is <= 0)
            errors.Add(new ValidationError("Geçerli bir kiracı seçilmelidir.", nameof(input.TenantId)));
        if (input.LeaseId is <= 0)
            errors.Add(new ValidationError("Geçerli bir sözleşme seçilmelidir.", nameof(input.LeaseId)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}

public sealed class GetLeasePreAllocationPreviewViewModelValidator : IValidator<GetLeasePreAllocationPreviewViewModel>
{
    private const int MaxIds = LeasePreAllocationPreviewInputRules.MaxIds;

    public ValidationResult Validate(GetLeasePreAllocationPreviewViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.SpaceIds.Count is 0 or > MaxIds || input.SpaceIds.Any(id => id <= 0))
            errors.Add(new ValidationError("Geçerli alanlar seçilmelidir.", nameof(input.SpaceIds)));
        if (input.TenantIds.Count > MaxIds || input.TenantIds.Any(id => id < 0))
            errors.Add(new ValidationError("Geçerli kiracılar seçilmelidir.", nameof(input.TenantIds)));
        if (!LeaseInputRules.IsStartDateProvided(input.StartDate))
            errors.Add(new ValidationError("Başlangıç tarihi zorunludur.", nameof(input.StartDate)));
        if (input.EndDate == default || input.EndDate <= input.StartDate)
            errors.Add(new ValidationError("Bitiş tarihi başlangıç tarihinden büyük olmalıdır.", nameof(input.EndDate)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
