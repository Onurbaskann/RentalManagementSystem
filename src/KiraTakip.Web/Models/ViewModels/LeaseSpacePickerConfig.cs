using KiraTakip.Models.Dtos.Lease;

namespace KiraTakip.Web.Models.ViewModels;

/// <summary>Alan ağacı seçicisi ve ön tahsis hatırlatması betiklerinin başlangıç yapılandırması (_LeaseSpaceSelectScripts).</summary>
public sealed record LeaseSpacePickerConfig(
    IReadOnlyList<LeaseSpaceRootDto> Roots,
    IReadOnlyList<LeaseSpaceOptionDto> Selected,
    bool Shared,
    bool Multiple,
    string FieldName,
    int? LeaseId,
    bool ReadOnly,
    IReadOnlyList<int> ShownPreAllocationIds,
    bool ConfirmPreAllocationRemoval,
    IReadOnlyDictionary<int, decimal>? BilledAreas = null,
    IReadOnlyDictionary<int, decimal>? SavedBilledAreas = null);
