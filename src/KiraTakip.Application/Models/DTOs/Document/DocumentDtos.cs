using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Document;

public sealed record DocumentDto(
    int Id,
    int OwnerId,
    int DocumentTypeId,
    string DocumentTypeName,
    string FileName,
    long FileSize,
    string? Description,
    DateTime CreatedAt);

public record GetDocumentsInput(
    DocumentOwnerType OwnerType,
    int OwnerId);

public record UploadDocumentInput(
    DocumentOwnerType OwnerType,
    int OwnerId,
    int DocumentTypeId,
    string FileName,
    string MimeType,
    byte[] Content,
    string? Description = null,
    bool InvalidateOld = true,
    int? ReplaceDocumentId = null);

public record DownloadDocumentInput(int DocumentId);

public record DeleteDocumentInput(int DocumentId);

public record GetDocumentTypesInput(
    DocumentOwnerType TargetEntity,
    bool RequiredOnly = false,
    TenantType? TenantType = null);

public record DocumentDownloadResult(KiraTakip.Models.Entities.Document Metadata, byte[] Content);

public record DocumentMutationResult(DocumentOwnerType OwnerType, int OwnerId);

public enum DocumentOperation
{
    View,
    Modify,
    UploadLeaseDraft
}

// Politikanın verdiği sonuç: işlem için izinli sahip türleri, kiracı kullanıcıda TenantId ve
// taslak belge yüklemede kullanıcının sözleşme onaylayıcısı olup olmadığı.
// Alan kapsamı burada taşınmaz; DocumentService reader'dan okur.
public record DocumentAccessContext(
    IReadOnlyList<DocumentOwnerType> AllowedOwnerTypes,
    int? TenantId = null,
    bool IsLeaseApprover = false);

public record GetDocumentsForOwnersInput(
    DocumentOwnerType OwnerType,
    IReadOnlyList<int> OwnerIds);

public record DocumentOwnerContextDto(
    int TenantId,
    IReadOnlyList<string> SpacePaths);
