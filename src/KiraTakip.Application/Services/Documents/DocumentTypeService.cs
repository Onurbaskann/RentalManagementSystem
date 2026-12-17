using KiraTakip.Domain.Common;
using KiraTakip.Data;
using KiraTakip.Domain.Documents;
using KiraTakip.Helpers;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Documents;

namespace KiraTakip.Services.Documents;

public class DocumentTypeService(
    IDocumentTypeRepository documentTypeRepository,
    IUnitOfWork uow) : IDocumentTypeService
{
    public Task<PagedResult<DocumentTypeDto>> GetPagedListAsync(TableQuery query)
        => documentTypeRepository.GetPagedListAsync(query);

    public async Task<int> GetMaxSortOrderAsync()
    {
        return await documentTypeRepository.GetMaxSiraAsync();
    }

    public async Task CreateAsync(CreateInput input)
    {
        ValidateInput(input.Name, input.Description, input.AllowedExtensions, input.MaxSizeMb, input.SortOrder,
            input.TargetEntity, input.ApplicableTenantType);
        var kod = CodeSlugger.ToRequiredCode(
            input.Name,
            DocumentTypeInputRules.CodeMaxLength,
            nameof(input.Name),
            "DocumentType.NameProducesEmptyCode");
        Guard.InvalidField(
            await documentTypeRepository.KodExistsAsync(kod),
            nameof(input.Name),
            FieldRules.NameProducesExistingCodeMessage);

        var entity = new DocumentType
        {
            Code = kod,
            Name = input.Name.Trim(),
            Description = input.Description?.Trim(),
            TargetEntity = input.TargetEntity,
            ApplicableTenantType = input.ApplicableTenantType,
            Required = input.Required,
            AllowedExtensions = input.AllowedExtensions.Trim().ToLowerInvariant(),
            MaxSizeMb = input.MaxSizeMb,
            SortOrder = input.SortOrder,
            IsActive = input.IsActive,
            IsSystem = false
        };

        await documentTypeRepository.AddAsync(entity);
        await uow.SaveChangesAsync();
    }

    public async Task<DocumentTypeDto?> GetByIdAsync(GetDocumentTypeByIdInput input)
    {
        var entity = await documentTypeRepository.GetByIdAsync(input.DocumentTypeId);
        return entity is null || entity.IsDeleted
            ? null
            : new DocumentTypeDto(entity.Id, entity.Name, entity.Description, entity.TargetEntity, entity.Required,
                entity.AllowedExtensions, entity.MaxSizeMb, entity.SortOrder, entity.IsActive, entity.IsSystem,
                entity.ApplicableTenantType);
    }

    public async Task UpdateAsync(EditInput input)
    {
        var id = input.DocumentTypeId;
        var entity = await documentTypeRepository.GetByIdAsync(id);
        entity = Guard.NotFound(entity != null && !entity.IsDeleted ? entity : null, "Belge türü bulunamadı.");

        Guard.Conflict(
            !DocumentTypeLifecyclePolicy.CanChangeActiveState(
                entity.IsSystem,
                entity.IsActive,
                input.IsActive),
            "Sistem kaydı pasif yapılamaz.");

        // Sistem tiplerinde HedefEntite değiştirilemez
        var targetEntity = DocumentTypeLifecyclePolicy.ResolveTargetEntity(
            entity.IsSystem,
            entity.TargetEntity,
            input.TargetEntity);

        ValidateInput(input.Name, input.Description, input.AllowedExtensions, input.MaxSizeMb, input.SortOrder,
            targetEntity, input.ApplicableTenantType);
        var kod = CodeSlugger.ToRequiredCode(
            input.Name,
            DocumentTypeInputRules.CodeMaxLength,
            nameof(input.Name),
            "DocumentType.NameProducesEmptyCode");
        Guard.InvalidField(
            await documentTypeRepository.KodExistsAsync(kod, excludeId: id),
            nameof(input.Name),
            FieldRules.NameProducesExistingCodeMessage);

        entity.Code = kod;
        entity.Name = input.Name.Trim();
        entity.Description = input.Description?.Trim();
        entity.TargetEntity = targetEntity;
        entity.ApplicableTenantType = input.ApplicableTenantType;
        entity.Required = input.Required;
        entity.AllowedExtensions = input.AllowedExtensions.Trim().ToLowerInvariant();
        entity.MaxSizeMb = input.MaxSizeMb;
        entity.SortOrder = input.SortOrder;
        entity.IsActive = input.IsActive;

        await uow.SaveChangesAsync();
    }

    private static void ValidateInput(
        string? name,
        string? description,
        string? allowedExtensions,
        int maxSizeMb,
        int sortOrder,
        DocumentOwnerType targetEntity,
        DocumentTenantScope applicableTenantType)
    {
        Guard.InvalidField(
            !DocumentTypeInputRules.IsNameProvided(name),
            "Name",
            "Ad zorunludur.",
            "DocumentType.NameRequired");
        Guard.InvalidField(
            !DocumentTypeInputRules.IsNameWithinLimit(name),
            "Name",
            $"Ad en fazla {DocumentTypeInputRules.NameMaxLength} karakter olabilir.",
            "DocumentType.NameTooLong");
        Guard.InvalidField(
            !DocumentTypeInputRules.IsDescriptionWithinLimit(description),
            "Description",
            $"Açıklama en fazla {DocumentTypeInputRules.DescriptionMaxLength} karakter olabilir.",
            "DocumentType.DescriptionTooLong");
        Guard.InvalidField(
            !DocumentTypeInputRules.AreAllowedExtensionsProvided(allowedExtensions),
            "AllowedExtensions",
            "İzin verilen uzantılar zorunludur.",
            "DocumentType.AllowedExtensionsRequired");
        Guard.InvalidField(
            !DocumentTypeInputRules.AreAllowedExtensionsWithinLimit(allowedExtensions),
            "AllowedExtensions",
            $"İzin verilen uzantılar en fazla {DocumentTypeInputRules.AllowedExtensionsMaxLength} karakter olabilir.",
            "DocumentType.AllowedExtensionsTooLong");
        Guard.InvalidField(
            !DocumentTypeInputRules.IsMaxSizeMbInRange(maxSizeMb),
            "MaxSizeMb",
            $"Maksimum boyut {DocumentTypeInputRules.MaxSizeMbMin}-{DocumentTypeInputRules.MaxSizeMbMax} MB arasında olmalıdır.",
            "DocumentType.MaxSizeMbOutOfRange");
        Guard.InvalidField(
            !DocumentTypeInputRules.IsSortOrderInRange(sortOrder),
            "SortOrder",
            $"Sıra {DocumentTypeInputRules.SortOrderMin}-{DocumentTypeInputRules.SortOrderMax} arasında olmalıdır.",
            "DocumentType.SortOrderOutOfRange");
        Guard.InvalidField(
            !DocumentTypeInputRules.IsApplicableTenantTypeValid(targetEntity, applicableTenantType),
            "ApplicableTenantType",
            "Uygulanacak kiracı türü yalnız hedef kayıt tipi Kiracı iken seçilebilir.",
            "DocumentType.ApplicableTenantTypeInvalid");
    }

    public async Task<bool> ToggleStatusAsync(ToggleDocumentTypeStatusInput input)
    {
        var entity = await documentTypeRepository.GetByIdAsync(input.DocumentTypeId);
        entity = Guard.NotFound(entity != null && !entity.IsDeleted ? entity : null, "Belge türü bulunamadı.");

        Guard.Conflict(
            !DocumentTypeLifecyclePolicy.CanChangeActiveState(
                entity.IsSystem,
                entity.IsActive,
                !entity.IsActive),
            "Sistem kaydı pasif yapılamaz.");

        entity.IsActive = !entity.IsActive;
        await uow.SaveChangesAsync();

        return entity.IsActive;
    }

    public async Task DeleteAsync(DeleteDocumentTypeInput input)
    {
        var entity = await documentTypeRepository.GetByIdAsync(input.DocumentTypeId);
        entity = Guard.NotFound(entity != null && !entity.IsDeleted ? entity : null, "Belge türü bulunamadı.");

        Guard.Conflict(!DocumentTypeLifecyclePolicy.CanDelete(entity.IsSystem), "Sistem kaydı silinemez.");

        entity.IsDeleted = true;
        await uow.SaveChangesAsync();
    }
}
