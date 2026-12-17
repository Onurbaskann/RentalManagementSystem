using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Models.Entities;

namespace KiraTakip.Services.Interfaces.Documents;

public interface IDocumentTypeService
{
    Task<PagedResult<DocumentTypeDto>> GetPagedListAsync(TableQuery query);
    Task<int> GetMaxSortOrderAsync();
    Task CreateAsync(CreateInput input);
    Task<DocumentTypeDto?> GetByIdAsync(GetDocumentTypeByIdInput input);
    Task UpdateAsync(EditInput input);
    Task<bool> ToggleStatusAsync(ToggleDocumentTypeStatusInput input);
    Task DeleteAsync(DeleteDocumentTypeInput input);
}
