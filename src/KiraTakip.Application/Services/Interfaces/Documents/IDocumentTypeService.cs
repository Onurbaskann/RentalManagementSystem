using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Models.Entities;

namespace KiraTakip.Services.Interfaces.Documents;

public interface IDocumentTypeService
{
    Task<List<DocumentType>> GetListAsync();
    Task<PagedResult<DocumentType>> GetPagedListAsync(TableQuery query);
    Task<int> GetMaxSortOrderAsync();
    Task CreateAsync(CreateInput input);
    Task<DocumentType?> GetByIdAsync(GetDocumentTypeByIdInput input);
    Task UpdateAsync(EditInput input);
    Task<bool> ToggleStatusAsync(ToggleDocumentTypeStatusInput input);
    Task DeleteAsync(DeleteDocumentTypeInput input);
}
