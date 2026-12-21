using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Documents;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Payments;
using KiraTakip.Repositories.Interfaces.Tenants;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Models.Dtos.Document;

namespace KiraTakip.Services.Documents;

public class DocumentService(
    IDocumentRepository documentRepository,
    IDocumentContentRepository documentContentRepository,
    IDocumentTypeRepository documentTypeRepository,
    ITenantRepository tenantRepository,
    ILeaseRepository leaseRepository,
    IPaymentAllocationRepository paymentAllocationRepository,
    IDocumentAccessPolicy accessPolicy,
    IPermissionScopeReader scopeReader,
    ICurrentUserContext currentUserContext,
    IUnitOfWork unitOfWork,
    IBusinessClock clock) : IDocumentService
{
    // ── K / KT: kullanıcı kapsamlı girişler ──────────────────────────────
    public async Task<List<DocumentDto>> GetListAsync(GetDocumentsInput input)
    {
        var access = await accessPolicy.GetAsync(DocumentOperation.View);
        var ownerContext = Guard.NotFound(
            await GetOwnerContextAsync(input.OwnerType, input.OwnerId, access.TenantId.HasValue),
            "Belge sahibi kayıt bulunamadı.",
            "Document.OwnerNotFound");
        await EnsureAccessAsync(input.OwnerType, input.OwnerId, ownerContext, access);

        return (await documentRepository.GetListAsync(input.OwnerType, input.OwnerId)).Select(ToDto).ToList();
    }

    public async Task<Dictionary<int, List<DocumentDto>>> GetListsAsync(
        GetDocumentsForOwnersInput input)
    {
        if (input.OwnerIds.Count == 0) return [];

        var access = await accessPolicy.GetAsync(DocumentOperation.View);
        Guard.Forbidden(
            !access.AllowedOwnerTypes.Contains(input.OwnerType),
            "Bu belge üzerinde işlem yetkiniz bulunmuyor.",
            "Document.Forbidden");

        var ownerIds = input.OwnerIds.Distinct().ToList();
        var visibleOwnerIds = new List<int>();
        foreach (var ownerId in ownerIds)
        {
            var ownerContext = await GetOwnerContextAsync(input.OwnerType, ownerId, access.TenantId.HasValue);
            if (ownerContext != null
                && await IsOwnerVisibleAsync(input.OwnerType, ownerId, ownerContext, access))
                visibleOwnerIds.Add(ownerId);
        }

        var documents = visibleOwnerIds.Count == 0
            ? []
            : await documentRepository.GetListAsync(input.OwnerType, visibleOwnerIds);
        return ownerIds.ToDictionary(
            ownerId => ownerId,
            ownerId => documents.Where(document => document.OwnerId == ownerId).Select(ToDto).ToList());
    }

    public async Task UploadAsync(UploadDocumentInput input)
    {
        var access = await accessPolicy.GetAsync(DocumentOperation.Modify);
        await UploadCoreAsync(input, async () =>
        {
            var ownerContext = Guard.NotFound(
                await GetOwnerContextAsync(input.OwnerType, input.OwnerId, access.TenantId.HasValue),
                "Belge sahibi kayıt bulunamadı.",
                "Document.OwnerNotFound");
            await EnsureAccessAsync(input.OwnerType, input.OwnerId, ownerContext, access);
        });
    }

    // R04 (a): sözleşme taslağına belge yükleme. Lease.UploadDraftDocument izni + (taslak sahibi veya Onay Bekliyor
    // durumunda Lease.Approve onaylayıcısı) + alan kapsamı; Lease.Edit aranmaz. Kapsam dışı veya taslak olmayan
    // sözleşme NotFound (mevcut davranış), başkasının taslağı (onaylayıcı değilse) Forbidden.
    public async Task UploadLeaseDraftDocumentAsync(UploadDocumentInput input)
    {
        Guard.Against(
            input.OwnerType != DocumentOwnerType.Lease,
            "Geçersiz belge sahibi türü.",
            "Document.InvalidOwnerType");

        var access = await accessPolicy.GetAsync(DocumentOperation.UploadLeaseDraft);
        Guard.Forbidden(
            !access.AllowedOwnerTypes.Contains(DocumentOwnerType.Lease),
            "Bu belge üzerinde işlem yetkiniz bulunmuyor.",
            "Document.Forbidden");

        await UploadCoreAsync(input, async () =>
        {
            var draft = await leaseRepository.GetDraftUploadContextAsync(input.OwnerId);
            var inScope = draft != null
                && scopeReader.AreAllSpacesInScope(draft.SpacePaths);
            Guard.NotFound(
                inScope ? draft : null,
                "Belge sahibi kayıt bulunamadı.",
                "Document.OwnerNotFound");
            Guard.Forbidden(
                !string.Equals(draft!.OwnerUserId, currentUserContext.UserId, StringComparison.Ordinal)
                    && !(access.IsLeaseApprover && draft.Status == LeaseStatus.Draft),
                "Bu belge üzerinde işlem yetkiniz bulunmuyor.",
                "Document.Forbidden");
        });
    }

    public async Task<DocumentDownloadResult> DownloadAsync(DownloadDocumentInput input)
    {
        var metadata = Guard.NotFound(
            await documentRepository.GetMetadataAsync(input.DocumentId),
            $"Belge {input.DocumentId} bulunamadı.",
            "Document.NotFound");

        var access = await accessPolicy.GetAsync(DocumentOperation.View);
        var ownerContext = Guard.NotFound(
            await GetOwnerContextAsync(metadata.OwnerType, metadata.OwnerId, access.TenantId.HasValue),
            "Belge sahibi kayıt bulunamadı.",
            "Document.OwnerNotFound");
        await EnsureAccessAsync(metadata.OwnerType, metadata.OwnerId, ownerContext, access);

        var content = Guard.NotFound(
            await documentContentRepository.GetContentAsync(input.DocumentId),
            "Belge içeriği bulunamadı.",
            "Document.ContentNotFound");

        return new DocumentDownloadResult(metadata, content);
    }

    public async Task<DocumentMutationResult> DeleteAsync(DeleteDocumentInput input)
    {
        var metadata = Guard.NotFound(
            await documentRepository.GetMetadataAsync(input.DocumentId),
            "Belge bulunamadı.",
            "Document.NotFound");

        var access = await accessPolicy.GetAsync(DocumentOperation.Modify);
        var ownerContext = Guard.NotFound(
            await GetOwnerContextAsync(metadata.OwnerType, metadata.OwnerId, access.TenantId.HasValue),
            "Belge sahibi kayıt bulunamadı.",
            "Document.OwnerNotFound");
        await EnsureAccessAsync(metadata.OwnerType, metadata.OwnerId, ownerContext, access);
        Guard.Conflict(
            metadata.DocumentType.Required,
            "Zorunlu belge silinemez.",
            "Document.Required");

        var document = Guard.NotFound(
            await documentRepository.FindAsync(input.DocumentId),
            "Belge bulunamadı.",
            "Document.NotFound");
        document.IsDeleted = true;

        await unitOfWork.SaveChangesAsync();

        return new DocumentMutationResult(document.OwnerType, document.OwnerId);
    }

    // ── G ────────────────────────────────────────────────────────────────
    public async Task<List<DocumentTypeDto>> GetTypesAsync(GetDocumentTypesInput input)
        => (await documentTypeRepository.GetForTargetAsync(input.TargetEntity, input.RequiredOnly, input.TenantType))
            .Select(type => new DocumentTypeDto(type.Id, type.Name, type.Description, type.TargetEntity, type.Required,
                type.AllowedExtensions, type.MaxSizeMb, type.SortOrder, type.IsActive, type.IsSystem,
                type.ApplicableTenantType))
            .ToList();

    // ── I: yeni kayıt belge çekirdeği ────────────────────────────────────
    // Yalnız aynı işlemde oluşturulan kaydın Id'siyle çağrılır (TenantService.CreateAsync, sözleşme taslağı oluşturma,
    // PaymentService.ReportTenantPaymentAsync). Kapsam/izin okunmaz; yalnız sahibin varlığı doğrulanır.
    public async Task AttachToCreatedRecordAsync(UploadDocumentInput input)
        => await UploadCoreAsync(input, async () =>
        {
            Guard.NotFound(
                await GetOwnerContextAsync(input.OwnerType, input.OwnerId, tenantPortalOnly: false),
                "Belge sahibi kayıt bulunamadı.",
                "Document.OwnerNotFound");
        });

    // ── Ortak yükleme çekirdeği ──────────────────────────────────────────
    private async Task UploadCoreAsync(UploadDocumentInput input, Func<Task> authorizeOwnerAsync)
    {
        DocumentInputGuard.Ensure(input, "File");

        Guard.Against(
            input.OwnerType is not DocumentOwnerType.Tenant
                and not DocumentOwnerType.Lease
                and not DocumentOwnerType.Payment,
            "Geçersiz belge sahibi türü.",
            "Document.InvalidOwnerType");

        var documentType = Guard.NotFound(
            await documentTypeRepository.GetByIdAsync(input.DocumentTypeId),
            "Belge türü bulunamadı.",
            "DocumentType.NotFound");

        Guard.Conflict(
            !documentType.IsActive,
            "Pasif belge türüne dosya yüklenemez.",
            "DocumentType.Inactive");
        Guard.Conflict(
            documentType.TargetEntity != input.OwnerType,
            "Seçilen belge türü bu kayıt için kullanılamaz.",
            "DocumentType.OwnerMismatch");

        var extension = Path.GetExtension(input.FileName).TrimStart('.');
        var allowedExtensions = documentType.AllowedExtensions
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(item => item.TrimStart('.'));
        Guard.Against(
            string.IsNullOrWhiteSpace(extension)
                || !allowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase),
            "Desteklenmeyen dosya türü.",
            "Document.UnsupportedExtension");
        Guard.Against(
            input.Content.LongLength > documentType.MaxSizeMb * 1024L * 1024L,
            $"Dosya boyutu {documentType.MaxSizeMb} MB sınırını aşıyor.",
            "Document.FileTooLarge");

        await authorizeOwnerAsync();

        if (input.OwnerType == DocumentOwnerType.Tenant
            && documentType.ApplicableTenantType != DocumentTenantScope.Hepsi)
        {
            var tenant = await tenantRepository.GetByIdIgnoreQueryFiltersAsync(input.OwnerId);
            Guard.InvalidField(
                tenant is not null && (int)tenant.Type != (int)documentType.ApplicableTenantType,
                DocumentUploadTypeGuard.FieldName(documentType.Id),
                "Geçersiz belge türü.",
                "Tenant.InvalidDocumentType");
        }

        Document? oldDocument;
        if (input.ReplaceDocumentId is { } replaceId)
        {
            // Güncelle: yalnız seçilen belge değişir; aynı türdeki diğer belgeler geçerli kalır.
            var target = await documentRepository.FindAsync(replaceId);
            oldDocument = Guard.NotFound(
                target is { IsDeleted: false, IsInvalid: false }
                    && target.OwnerType == input.OwnerType
                    && target.OwnerId == input.OwnerId
                    && target.DocumentTypeId == input.DocumentTypeId
                    ? target
                    : null,
                "Güncellenecek belge bulunamadı.",
                "Document.ReplaceTargetNotFound");
        }
        else
        {
            oldDocument = input.InvalidateOld
                ? await documentRepository.GetCurrentAsync(input.OwnerType, input.OwnerId, input.DocumentTypeId)
                : null;
        }

        var newDocument = new Document
        {
            DocumentTypeId = input.DocumentTypeId,
            OwnerType = input.OwnerType,
            OwnerId = input.OwnerId,
            FileName = Path.GetFileName(input.FileName),
            MimeType = input.MimeType,
            FileSize = input.Content.Length,
            Description = input.Description,
            IsActive = true,
            Content = new DocumentContent { Content = input.Content }
        };

        await documentRepository.AddAsync(newDocument);
        await unitOfWork.SaveChangesAsync(); // Id üretiliyor

        if (oldDocument != null)
        {
            oldDocument.IsInvalid = true;
            oldDocument.InvalidationDate = clock.Now;
            oldDocument.ReplacedByDocumentId = newDocument.Id;

            await unitOfWork.SaveChangesAsync();
        }
    }

    private async Task<DocumentOwnerContextDto?> GetOwnerContextAsync(
        DocumentOwnerType ownerType,
        int ownerId,
        bool tenantPortalOnly)
    {
        switch (ownerType)
        {
            case DocumentOwnerType.Tenant:
                return await tenantRepository.GetDocumentOwnerContextAsync(ownerId);
            case DocumentOwnerType.Lease:
                var leaseContext = await leaseRepository.GetDocumentOwnerContextAsync(ownerId, tenantPortalOnly);
                return leaseContext == null
                    ? null
                    : new DocumentOwnerContextDto(leaseContext.TenantId, leaseContext.SpacePaths);
            case DocumentOwnerType.Payment:
                return await paymentAllocationRepository.GetDocumentOwnerContextAsync(ownerId);
            default:
                return null;
        }
    }

    private async Task EnsureAccessAsync(
        DocumentOwnerType ownerType,
        int ownerId,
        DocumentOwnerContextDto ownerContext,
        DocumentAccessContext access)
    {
        Guard.Forbidden(
            !access.AllowedOwnerTypes.Contains(ownerType),
            "Bu belge üzerinde işlem yetkiniz bulunmuyor.",
            "Document.Forbidden");

        Guard.Forbidden(
            access.TenantId.HasValue
                && ownerContext.TenantId != access.TenantId.Value,
            "Bu belge yetki kapsamınızın dışındadır.",
            "Document.TenantOutOfScope");

        Guard.Forbidden(
            !await IsInSpaceScopeAsync(ownerType, ownerId, ownerContext, access),
            "Bu belge yetki kapsamınızın dışındadır.",
            "Document.OutOfScope");
    }

    // Toplu liste: tür izni serviste önceden denetlenir; kapsam dışı sahip istisna değil boş sonuç üretir.
    private async Task<bool> IsOwnerVisibleAsync(
        DocumentOwnerType ownerType,
        int ownerId,
        DocumentOwnerContextDto ownerContext,
        DocumentAccessContext access)
        => (!access.TenantId.HasValue || ownerContext.TenantId == access.TenantId.Value)
            && await IsInSpaceScopeAsync(ownerType, ownerId, ownerContext, access);

    // S3: sözleşme ve ödeme belgesi → alan kapsamı. Kiracı (şirket) belgesi → kiracı kullanıcıda yalnız TenantId,
    // iç kullanıcıda D2 "kapsamdaki kiracı" (TenantRepository kapsam kuralı; sözleşmesiz kiracı yalnız global, D3).
    private async Task<bool> IsInSpaceScopeAsync(
        DocumentOwnerType ownerType,
        int ownerId,
        DocumentOwnerContextDto ownerContext,
        DocumentAccessContext access)
    {
        if (ownerType == DocumentOwnerType.Tenant)
            return access.TenantId.HasValue
                || await tenantRepository.IsInScopeAsync(ownerId, scopeReader.SpaceScope);

        return scopeReader.AreAllSpacesInScope(ownerContext.SpacePaths);
    }

    private static DocumentDto ToDto(Document document) => new(
        document.Id,
        document.OwnerId,
        document.DocumentTypeId,
        document.DocumentType?.Name ?? string.Empty,
        document.FileName,
        document.FileSize,
        document.Description,
        document.CreatedAt);
}
