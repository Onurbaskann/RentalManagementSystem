using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Lease;

public sealed record GetLeaseSpaceOptionsInput(IReadOnlyCollection<int> SpaceIds);

/// <summary>Sözleşme formundaki ağaç seçicide bir düğümün seçilebilirlik durumu (verilen tarih aralığına göre).</summary>
public enum LeaseSpaceNodeState
{
    /// <summary>Seçilebilir.</summary>
    Selectable = 1,
    /// <summary>Seçilebilir; kiracının kendi aktif ön tahsisiyle çakışıyor (taslakla dönüşür ya da kaldırılır).</summary>
    OwnPreAllocation = 2,
    /// <summary>Seçilemez: tarih aralığında sözleşmeyle dolu (ata/torun dahil).</summary>
    Occupied = 3,
    /// <summary>Seçilemez: tarih aralığında başka kiracının aktif ön tahsisi var (ata/torun dahil).</summary>
    PreAllocated = 4,
    /// <summary>Seçilemez: kiralanabilir değil (yalnız yapı düğümü).</summary>
    NotSelectable = 5
}

public sealed record LeaseSpaceTreeRow(
    int Id,
    int? ParentId,
    string Name,
    string NamePath,
    string Path,
    decimal Area,
    SpaceUsage Usage,
    int SortOrder);

public sealed record LeaseSpaceTreeNodeDto(
    int Id,
    int? ParentId,
    string Name,
    string NamePath,
    decimal Area,
    int Depth,
    LeaseSpaceNodeState State)
{
    public bool IsSelectable => State is LeaseSpaceNodeState.Selectable or LeaseSpaceNodeState.OwnPreAllocation;
}

public sealed record LeaseSpaceRootDto(int Id, string Name);

/// <summary>
/// Kök başına ağaç sorgusu. TenantId boşsa kiracının kendi ön tahsisi ayrıştırılmaz (grup formu).
/// LeaseId verilirse o sözleşmenin kendi tuttuğu aralık doluluk sayılmaz (taslak düzenleme).
/// </summary>
public sealed record GetLeaseSpaceTreeInput(
    int RootId,
    DateTime StartDate,
    DateTime EndDate,
    int? TenantId,
    int? LeaseId);

/// <summary>
/// Taslak açılınca ön tahsise ne olacağının önizlemesi. ToRemove yalnız kapsamdaki ön tahsisleri ad ve tarihle
/// listeler; kapsam dışı olanlar listelenmez, HasOutOfScopeRemoval = true olur (K65: taslak engellenir).
/// </summary>
public sealed record GetLeasePreAllocationPreviewInput(
    IReadOnlyList<int> SpaceIds,
    IReadOnlyList<int> TenantIds,
    DateTime StartDate,
    DateTime EndDate);

public sealed record PreAllocationReminderDto(
    int Id,
    int SpaceId,
    string SpaceNamePath,
    DateTime StartDate,
    DateTime EndDate,
    DateTime HoldUntil);

public sealed record LeasePreAllocationPreviewDto(
    IReadOnlyList<PreAllocationReminderDto> ToConvert,
    IReadOnlyList<PreAllocationReminderDto> ToRemove,
    bool HasOutOfScopeRemoval)
{
    public static LeasePreAllocationPreviewDto Empty { get; } = new([], [], false);
}
