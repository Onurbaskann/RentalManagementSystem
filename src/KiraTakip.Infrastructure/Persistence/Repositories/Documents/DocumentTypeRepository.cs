using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Data;
using KiraTakip.Repositories.Common;
using KiraTakip.Repositories.Interfaces.Documents;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Repositories.Documents;

public class DocumentTypeRepository(ApplicationDbContext ctx) : RepositoryBase<DocumentType>(ctx), IDocumentTypeRepository
{
    public async Task<int> GetMaxSiraAsync()
        => await _dbSet.AsNoTracking().MaxAsync(b => (int?)b.SortOrder) ?? 0;

    public async Task<bool> KodExistsAsync(string kod, int? excludeId = null)
        => await _dbSet.AsNoTracking()
            .AnyAsync(b => b.Code == kod && !b.IsDeleted && (excludeId == null || b.Id != excludeId));

    public Task<List<DocumentType>> GetForTargetAsync(
        Models.Enums.DocumentOwnerType targetEntity,
        bool requiredOnly,
        Models.Enums.TenantType? tenantType = null)
    {
        var scope = tenantType.HasValue
            ? (Models.Enums.DocumentTenantScope?)(Models.Enums.DocumentTenantScope)(int)tenantType.Value
            : null;
        return _dbSet
            .AsNoTracking()
            .Where(type => type.TargetEntity == targetEntity && type.IsActive && (!requiredOnly || type.Required))
            .Where(type => scope == null
                || type.ApplicableTenantType == Models.Enums.DocumentTenantScope.Hepsi
                || type.ApplicableTenantType == scope)
            .OrderBy(type => type.SortOrder)
            .ToListAsync();
    }

    public Task<PagedResult<DocumentTypeDto>> GetPagedListAsync(TableQuery tableQuery)
    {
        var query = _dbSet.AsNoTracking().Where(type => !type.IsDeleted);
        if (!string.IsNullOrWhiteSpace(tableQuery.Q))
        {
            var search = tableQuery.Q.Trim();
            query = query.Where(type => type.Name.Contains(search) || type.Code.Contains(search));
        }
        return GetPagedResultAsync(
            query,
            query.OrderBy(type => type.SortOrder).ThenBy(type => type.Name).ThenBy(type => type.Id)
                .Select(type => new DocumentTypeDto(type.Id, type.Name, type.Description, type.TargetEntity, type.Required,
                    type.AllowedExtensions, type.MaxSizeMb, type.SortOrder, type.IsActive, type.IsSystem, type.ApplicableTenantType)),
            tableQuery);
    }
}
