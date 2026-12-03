using KiraTakip.Domain.Documents;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Document;

namespace KiraTakip.Services.Documents;

internal static class DocumentInputGuard
{
    public static void Ensure(UploadDocumentInput input, string fileField)
    {
        Guard.InvalidField(
            !DocumentInputRules.IsContentProvided(input.Content),
            fileField,
            "Dosya içeriği boş olamaz.",
            "Document.ContentEmpty");
        Guard.InvalidField(
            !DocumentInputRules.IsValidFileName(input.FileName),
            fileField,
            $"Dosya adı en fazla {DocumentInputRules.FileNameMaxLength} karakter olabilir.",
            "Document.FileNameTooLong");
        Guard.InvalidField(
            !DocumentInputRules.IsValidMimeType(input.MimeType),
            fileField,
            $"Dosya içerik türü en fazla {DocumentInputRules.MimeTypeMaxLength} karakter olabilir.",
            "Document.MimeTypeTooLong");
        Guard.InvalidField(
            !DocumentInputRules.IsValidDescription(input.Description),
            nameof(input.Description),
            $"Açıklama en fazla {DocumentInputRules.DescriptionMaxLength} karakter olabilir.",
            "Document.DescriptionTooLong");
    }
}
