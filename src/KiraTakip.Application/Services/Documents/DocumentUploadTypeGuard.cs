using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.DocumentType;

namespace KiraTakip.Services.Documents;

internal static class DocumentUploadTypeGuard
{
    public static void EnsureAllowed(
        IEnumerable<int> uploadedTypeIds,
        IReadOnlyCollection<DocumentTypeDto> allowedTypes,
        string codePrefix)
    {
        var allowedIds = allowedTypes.Select(type => type.Id).ToHashSet();
        var seen = new HashSet<int>();
        foreach (var typeId in uploadedTypeIds)
        {
            Guard.InvalidField(
                !allowedIds.Contains(typeId),
                FieldName(typeId),
                "Geçersiz belge türü.",
                $"{codePrefix}.InvalidDocumentType");
            Guard.InvalidField(
                !seen.Add(typeId),
                FieldName(typeId),
                "Aynı belge türü için birden fazla dosya gönderilemez.",
                $"{codePrefix}.DuplicateDocumentType");
        }
    }

    public static string FieldName(int typeId) => $"dosya_{typeId}";
}
