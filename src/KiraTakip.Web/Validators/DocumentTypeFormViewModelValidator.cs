using KiraTakip.Domain.Documents;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class DocumentTypeFormViewModelValidator : IValidator<DocumentTypeFormViewModel>
{
    public ValidationResult Validate(DocumentTypeFormViewModel input)
    {
        var errors = new List<ValidationError>();

        if (!DocumentTypeInputRules.IsNameProvided(input.Name))
            errors.Add(new ValidationError("Ad zorunludur.", nameof(input.Name)));
        else if (!DocumentTypeInputRules.IsNameWithinLimit(input.Name))
            errors.Add(new ValidationError($"Ad en fazla {DocumentTypeInputRules.NameMaxLength} karakter olabilir.", nameof(input.Name)));

        if (!DocumentTypeInputRules.IsDescriptionWithinLimit(input.Description))
            errors.Add(new ValidationError($"Açıklama en fazla {DocumentTypeInputRules.DescriptionMaxLength} karakter olabilir.", nameof(input.Description)));

        if (!DocumentTypeInputRules.AreAllowedExtensionsProvided(input.AllowedExtensions))
            errors.Add(new ValidationError("İzin verilen uzantılar zorunludur.", nameof(input.AllowedExtensions)));
        else if (!DocumentTypeInputRules.AreAllowedExtensionsWithinLimit(input.AllowedExtensions))
            errors.Add(new ValidationError($"İzin verilen uzantılar en fazla {DocumentTypeInputRules.AllowedExtensionsMaxLength} karakter olabilir.", nameof(input.AllowedExtensions)));

        if (!DocumentTypeInputRules.IsMaxSizeMbInRange(input.MaxSizeMb))
            errors.Add(new ValidationError($"Maksimum boyut {DocumentTypeInputRules.MaxSizeMbMin}-{DocumentTypeInputRules.MaxSizeMbMax} MB arasında olmalıdır.", nameof(input.MaxSizeMb)));

        if (!DocumentTypeInputRules.IsSortOrderInRange(input.SortOrder))
            errors.Add(new ValidationError($"Sıra {DocumentTypeInputRules.SortOrderMin}-{DocumentTypeInputRules.SortOrderMax} arasında olmalıdır.", nameof(input.SortOrder)));

        if (!DocumentTypeInputRules.IsApplicableTenantTypeValid(input.TargetEntity, input.ApplicableTenantType))
            errors.Add(new ValidationError("Uygulanacak kiracı türü yalnız hedef kayıt tipi Kiracı iken seçilebilir.", nameof(input.ApplicableTenantType)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
