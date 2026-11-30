using KiraTakip.Models.Dtos.Document;

namespace KiraTakip.Services.Interfaces.Documents;

/// <summary>
/// Geçerli kullanıcının izinlerinden belge işlemi için izinli sahip türlerini (sözleşme, ödeme, kiracı)
/// ve kiracı kullanıcıda TenantId'yi üretir. Kapsam (alan) kontrolü DocumentService'tedir.
/// </summary>
public interface IDocumentAccessPolicy
{
    Task<DocumentAccessContext> GetAsync(
        DocumentOperation operation,
        CancellationToken cancellationToken = default);
}
