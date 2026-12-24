using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class GetDefaultLeaseLineItemsViewModelValidator : IValidator<GetDefaultLeaseLineItemsViewModel>
{
    public ValidationResult Validate(GetDefaultLeaseLineItemsViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.SpaceId <= 0)
            errors.Add(new ValidationError("Geçerli bir alan seçilmelidir.", nameof(input.SpaceId)));
        if (input.TenantId <= 0)
            errors.Add(new ValidationError("Geçerli bir kiracı seçilmelidir.", nameof(input.TenantId)));
        if (input.StartDate == default)
            errors.Add(new ValidationError("Başlangıç tarihi zorunludur.", nameof(input.StartDate)));
        if (input.LeaseId is <= 0)
            errors.Add(new ValidationError("Geçerli bir sözleşme seçilmelidir.", nameof(input.LeaseId)));
        if (!Enum.IsDefined(input.BillingPeriod))
            errors.Add(new ValidationError("Geçerli bir faturalama dönemi seçilmelidir.", nameof(input.BillingPeriod)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
