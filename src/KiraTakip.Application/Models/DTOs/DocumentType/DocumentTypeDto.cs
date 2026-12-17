using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.DocumentType;

public sealed record DocumentTypeDto(
    int Id,
    string Name,
    string? Description,
    DocumentOwnerType TargetEntity,
    bool Required,
    string AllowedExtensions,
    int MaxSizeMb,
    int SortOrder,
    bool IsActive,
    bool IsSystem,
    DocumentTenantScope ApplicableTenantType);
