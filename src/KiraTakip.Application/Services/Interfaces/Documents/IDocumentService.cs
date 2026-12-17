using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Dtos.Document;

namespace KiraTakip.Services.Interfaces.Documents;

public interface IDocumentService
{
    Task<List<DocumentDto>> GetListAsync(GetDocumentsInput input);
    Task<Dictionary<int, List<DocumentDto>>> GetListsAsync(GetDocumentsForOwnersInput input);
    Task UploadAsync(UploadDocumentInput input);
    Task UploadLeaseDraftDocumentAsync(UploadDocumentInput input);
    // I: yalnız aynı işlemde oluşturulan kaydın Id'siyle çağrılır; kapsam/izin okumaz.
    Task AttachToCreatedRecordAsync(UploadDocumentInput input);
    Task<DocumentDownloadResult> DownloadAsync(DownloadDocumentInput input);
    Task<DocumentMutationResult> DeleteAsync(DeleteDocumentInput input);
    Task<List<DocumentTypeDto>> GetTypesAsync(GetDocumentTypesInput input);
}
