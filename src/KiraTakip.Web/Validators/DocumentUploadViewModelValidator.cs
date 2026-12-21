using KiraTakip.Infrastructure.Validation;
using KiraTakip.Domain.Documents;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class DocumentUploadViewModelValidator : IValidator<DocumentUploadViewModel>
{
    public ValidationResult Validate(DocumentUploadViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.OwnerType is not DocumentOwnerType.Tenant
            and not DocumentOwnerType.Lease
            and not DocumentOwnerType.Payment)
            errors.Add(new ValidationError("Geçersiz belge sahibi türü.", nameof(input.OwnerType)));

        if (input.OwnerId < 1)
            errors.Add(new ValidationError("Geçersiz belge sahibi.", nameof(input.OwnerId)));

        if (input.DocumentTypeId < 1)
            errors.Add(new ValidationError("Belge türü seçilmelidir.", nameof(input.DocumentTypeId)));

        if (input.ReplaceDocumentId is < 1)
            errors.Add(new ValidationError("Güncellenecek belge geçersiz.", nameof(input.ReplaceDocumentId)));

        if (input.File == null || input.File.Length == 0)
        {
            errors.Add(new ValidationError("Dosya seçilmedi.", nameof(input.File)));
        }
        else
        {
            if (!DocumentInputRules.IsValidFileName(input.File.FileName))
                errors.Add(new ValidationError($"Dosya adı en fazla {DocumentInputRules.FileNameMaxLength} karakter olabilir.", nameof(input.File)));

            if (!DocumentInputRules.IsValidMimeType(input.File.ContentType))
                errors.Add(new ValidationError($"Dosya içerik türü en fazla {DocumentInputRules.MimeTypeMaxLength} karakter olabilir.", nameof(input.File)));
        }

        if (!DocumentInputRules.IsValidDescription(input.Description))
            errors.Add(new ValidationError($"Açıklama en fazla {DocumentInputRules.DescriptionMaxLength} karakter olabilir.", nameof(input.Description)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
