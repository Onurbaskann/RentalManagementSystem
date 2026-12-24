using KiraTakip.Models;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Lease;

namespace KiraTakip.Services.Interfaces.Leases;

public interface ILeaseService
{
    Task<List<LeaseListItemDto>> GetAllAsync(GetLeasesInput input);
    Task<PagedResult<LeaseListItemDto>> GetPagedAsync(GetPagedLeasesInput input);
    Task<int> GetTerminatedCountAsync(GetTerminatedLeaseCountInput input);
    /// <summary>Kapsamlı detay; yoksa NotFound, kapsam dışıysa Forbidden.</summary>
    Task<LeaseDetailDto> GetDetailsAsync(GetLeaseDetailsInput input);
    Task<LeaseDetailDto> GetTenantDetailsAsync(GetTenantLeaseDetailsInput input);
    /// <summary>Ağaç seçicinin başlangıç düğümleri (kapsamdaki aktif alan kökleri).</summary>
    Task<IReadOnlyList<LeaseSpaceRootDto>> GetSpaceTreeRootsAsync();
    /// <summary>
    /// Kök başına ağaç: kök ve aktif torunları, her düğümde verilen tarih aralığına göre durum (seçilebilir / dolu /
    /// ön tahsisli / kiracının kendi ön tahsisi). Kök kapsam dışıysa ya da yoksa boş liste. Ön sıralı (kök önce).
    /// </summary>
    Task<IReadOnlyList<LeaseSpaceTreeNodeDto>> GetSpaceTreeAsync(GetLeaseSpaceTreeInput input);
    /// <summary>Verilen alanların seçici gösterimi (yalnız kapsamdakiler).</summary>
    Task<List<LeaseSpaceOptionDto>> GetSpaceOptionsAsync(GetLeaseSpaceOptionsInput input);
    /// <summary>Taslak açılınca dönüşecek / kaldırılacak aktif ön tahsisler (yazma yok, kilit yok; kaldırılacak liste ShownPreAllocationIds ile karşılaştırılır).</summary>
    Task<LeasePreAllocationPreviewDto> GetPreAllocationPreviewAsync(GetLeasePreAllocationPreviewInput input);
    LeaseFormSettingsDto GetFormSettings();
    Task<int> CreateDraftAsync(CreateLeaseDraftInput input);
    Task<LeaseDraftEditDto?> GetDraftForEditAsync(GetLeaseDraftInput input);
    Task<IReadOnlyList<LeaseReviewHistoryDto>> GetReviewHistoryAsync(GetLeaseReviewHistoryInput input);
    Task UpdateDraftAsync(UpdateLeaseDraftInput input);
    Task ResubmitRevisionAsync(ResubmitLeaseRevisionInput input);
    Task RequestRevisionAsync(RequestLeaseRevisionInput input);
    Task ApproveAsync(ApproveLeaseInput input);
    Task<LeaseApprovalPreviewDto> GetApprovalPreviewAsync(GetLeaseApprovalPreviewInput input);
    Task DeleteDraftAsync(DeleteLeaseDraftInput input);
    Task ExtendAsync(ExtendLeaseInput input);
    Task<LeaseExtensionPreviewDto> GetExtensionPreviewAsync(GetLeaseExtensionPreviewInput input);
    Task<IReadOnlyList<RetainedChargeDto>> TerminateAsync(TerminateLeaseInput input);
    Task UpdateDueDateAsync(UpdateLeaseDueDateInput input);
    Task UpdatePerformanceBondAsync(UpdateLeasePerformanceBondInput input);
    Task<RegenerationPreviewDto> GetRegenerationPreviewAsync(GetRegenerationPreviewInput input);
    Task RegenerateAsync(RegenerateLeaseInput input);
    Task<IList<ChargeLineItemPreview>> GetDefaultLineItemsAsync(ComposeLeaseLineItemsInput input);
    Task<List<LeaseListItemDto>> GetByTenantAsync(GetLeasesByTenantInput input);
    Task<PagedResult<LeaseListItemDto>> GetTenantPortalLeasesPageAsync(GetTenantPortalLeasesPageInput input);
    /// <summary>Sözleşmenin alanlarından herhangi birini paylaşan diğer sözleşmeler (sözleşmenin kendisi hariç). Hedef sözleşme kapsam dışıysa Forbidden, yoksa NotFound. Yalnız tüm alanları kapsamda olanlar (K32).</summary>
    Task<List<LeaseListItemDto>> GetSameAreaLeasesAsync(GetSameAreaLeasesInput input);
    /// <summary>Alanın kendisi ve alt ağacındaki sözleşmeler (tüm durumlar, sayfalı); hedef alan kapsamda değilse Forbidden, yoksa NotFound. Yalnız tüm alanları kapsamda olan sözleşmeler (K32).</summary>
    Task<PagedResult<LeaseListItemDto>> GetSpaceLeasesPageAsync(GetSpaceLeasesPageInput input);
    Task<int> GetSpaceLeaseCountAsync(GetSpaceLeaseCountInput input);
    /// <summary>Alan başına sözleşme özeti: kiracı etiketi (tek kiracı adı ya da "Grup (N kiracı)"), sözleşme/grup bağlantı Id'si ve "Dolmak üzere" bayrağı. Kapsam dışı alan içeren sözleşmesi olan alan sözlükte yer almaz (K32).</summary>
    Task<Dictionary<int, SpaceLeaseSummaryDto>> GetSpaceLeaseSummariesAsync(GetSpaceLeaseSummariesInput input);
    Task<Dictionary<int, decimal?>> GetDepositsAsync(GetLeaseDepositsInput input);
}
