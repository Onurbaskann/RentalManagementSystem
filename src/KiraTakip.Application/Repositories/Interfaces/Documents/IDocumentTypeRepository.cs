using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Repositories.Interfaces.Common;

namespace KiraTakip.Repositories.Interfaces.Documents;

public interface IDocumentTypeRepository : IRepositoryBase<DocumentType>
{
    Task<PagedResult<DocumentTypeDto>> GetPagedListAsync(TableQuery query);
    Task<int> GetMaxSiraAsync();
    Task<bool> KodExistsAsync(string kod, int? excludeId = null);
    Task<List<DocumentType>> GetForTargetAsync(
        Models.Enums.DocumentOwnerType targetEntity,
        bool requiredOnly,
        Models.Enums.TenantType? tenantType = null);
}
