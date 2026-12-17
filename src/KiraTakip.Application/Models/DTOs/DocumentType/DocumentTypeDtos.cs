using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.DocumentType;

public record CreateInput(
    string Name,
    string? Description,
    DocumentOwnerType TargetEntity,
    DocumentTenantScope ApplicableTenantType,
    bool Required,
    string AllowedExtensions,
    int MaxSizeMb,
    int SortOrder,
    bool IsActive
);

public record EditInput(
    int DocumentTypeId,
    string Name,
    string? Description,
    DocumentOwnerType TargetEntity,
    DocumentTenantScope ApplicableTenantType,
    bool Required,
    string AllowedExtensions,
    int MaxSizeMb,
    int SortOrder,
    bool IsActive
);

public record GetDocumentTypeByIdInput(int DocumentTypeId);

public record ToggleDocumentTypeStatusInput(int DocumentTypeId);

public record DeleteDocumentTypeInput(int DocumentTypeId);
