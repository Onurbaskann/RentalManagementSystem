using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Hashids;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;

namespace KiraTakip.Web.Models.ViewModels;

public class SpaceFormViewModel
{
    public int RootId { get; set; }
    public int? ParentId { get; set; }
    public int SpaceTypeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; } = 1;
    public string? Description { get; set; }
    public decimal Area { get; set; }
    public SpaceUsage Usage { get; set; } = SpaceUsage.Rentable;
    public string City { get; set; } = string.Empty;
    public string District { get; set; } = string.Empty;
    public string Neighborhood { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
}

public class SpaceAddressFormViewModel
{
    public int RootId { get; set; }
    public string City { get; set; } = string.Empty;
    public string District { get; set; } = string.Empty;
    public string Neighborhood { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
}

public class SpaceAttributeValueFormItem
{
    public int AttributeDefinitionId { get; set; }
    public string? Value { get; set; }
}

public class SpaceAttributesFormViewModel
{
    public int RootId { get; set; }
    public List<SpaceAttributeValueFormItem> Values { get; set; } = new();
}

public class SpaceRateFormViewModel
{
    public int RootId { get; set; }
    public string Operation { get; set; } = SpaceRateOperations.Save;
    public int RateId { get; set; }
    public int TenantCategoryId { get; set; }
    public int ChargeTypeId { get; set; }
    public CalculationMethod CalculationMethod { get; set; } = CalculationMethod.Fixed;
    public decimal? UnitValue { get; set; }
    public decimal? KdvRate { get; set; }
}

public static class SpaceRateOperations
{
    public const string Save = "Save";
    public const string Delete = "Delete";
}

public static class SpaceTabs
{
    public const string General = "genel";
    public const string Children = "alt-alan";
    public const string Leases = "sozlesmeler";
    public const string Reservations = "rezervasyonlar";
    public const string Rates = "tarifeler";
    public const string History = "tarihce";

    private const string LegacyReservationRule = "rezervasyon";

    private static readonly string[] All = [General, Children, Leases, Reservations, Rates, History];

    public static string Resolve(string? tab)
        => string.Equals(tab, LegacyReservationRule, StringComparison.OrdinalIgnoreCase)
            ? Rates
            : All.FirstOrDefault(t => string.Equals(t, tab, StringComparison.OrdinalIgnoreCase)) ?? General;
}

public class SpaceIndexViewModel
{
    public SpaceRootPageDto Page { get; set; } = null!;
    public TableQuery Query { get; set; } = new();
}

public class SpaceCreateViewModel
{
    public SpaceFormViewModel Form { get; set; } = new();
    public List<SpaceTypeDto> Types { get; set; } = new();
    public string? ParentName { get; set; }
    public bool IsRoot => Form.ParentId == null;
}

public class SpaceEditViewModel
{
    public int Id { get; set; }
    public int RootId { get; set; }
    public string SpaceName { get; set; } = string.Empty;
    public string SpaceCode { get; set; } = string.Empty;
    public bool IsRoot { get; set; }
    public SpaceFormViewModel Form { get; set; } = new();
    public List<SpaceTypeDto> Types { get; set; } = new();
    public SpaceAddressFormViewModel Address { get; set; } = new();
    public List<SpaceAttributeDto> Attributes { get; set; } = new();
    public Dictionary<int, string> AttributeValues { get; set; } = new();
    public HashSet<int> RecommendedAttributeIds { get; set; } = new();
    public bool AreaLocked { get; set; }
}

public class SpaceTreeViewModel
{
    public SpaceTreeNodeDto Tree { get; set; } = null!;
    public SpaceTreeNodeDto SelectedNode { get; set; } = null!;
    public List<SpaceTreeNodeDto> Breadcrumb { get; set; } = new();
    public string ActiveTab { get; set; } = SpaceTabs.General;
    public SpaceReservationRuleDto? ReservationRule { get; set; }
    public SpaceDetailDto Selected { get; set; } = null!;
    public int RootId => Tree.Id;
    public List<SpaceHistoryDto> History { get; set; } = new();
    public SpaceAddressInput? Address { get; set; }
    public string? AddressSourceName { get; set; }
    public List<SpaceAttributeDto> Attributes { get; set; } = new();
    public Dictionary<int, string> AttributeValues { get; set; } = new();
    public List<SpaceRateDto> Rates { get; set; } = new();
    public Dictionary<int, string> TenantCategoryNames { get; set; } = new();
    public Dictionary<int, string> ChargeTypeNames { get; set; } = new();
    public Dictionary<int, ChargeTypeBehavior> ChargeTypeBehaviors { get; set; } = new();
    public List<SpaceDescendantRateDto> DescendantRates { get; set; } = new();
    public List<SpaceDescendantReservationRuleDto> DescendantReservationRules { get; set; } = new();
    public ParentRateCardViewModel? ParentRate { get; set; }
    public SpaceRateFormViewModel RateForm { get; set; } = new();
    public decimal? DefaultKdvRate { get; set; }
    public bool CanViewTenants { get; set; }
    public bool CanCreateReservationRule { get; set; }
    public bool CanEditReservationRule { get; set; }
    public bool CanViewLeases { get; set; }
    public bool CanViewReservations { get; set; }
    public bool CanCreateLease { get; set; }
    public bool CanCreateReservation { get; set; }
    public int LeaseCount { get; set; }
    public int ReservationCount { get; set; }
    public PagedResult<LeaseListItemDto>? LeasePage { get; set; }
    public PagedResult<ReservationListItemDto>? ReservationPage { get; set; }
    public TableQuery ListQuery { get; set; } = new();
    public Dictionary<int, SpaceLeaseSummaryDto> LeaseSummaries { get; set; } = new();

    public decimal ChildrenArea => SelectedNode.Children.Sum(c => c.Area);

    public IReadOnlyList<SpaceTreeNodeDto> CountedUnits
    {
        get
        {
            var nodes = SpaceTreeNodes.Flatten(SelectedNode).ToList();
            var withRentableDescendant = SpaceOccupancyPolicy.GetIdsWithActiveRentableDescendant(
                nodes.SelectMany(parent => parent.Children.Select(child => (child.Id, (int?)parent.Id, child.Usage, child.IsActive)))
                    .Prepend((SelectedNode.Id, (int?)null, SelectedNode.Usage, SelectedNode.IsActive)));
            return nodes
                .Where(n => SpaceOccupancyPolicy.IsCountedRentableUnit(n.IsActive, n.Usage, withRentableDescendant.Contains(n.Id)))
                .ToList();
        }
    }

    public HashSet<int> CountedUnitIds => CountedUnits.Select(n => n.Id).ToHashSet();

    public SpaceRootOccupancy Occupancy
        => SpaceRootOccupancy.FromLeaves(SelectedNode.OccupancyState, CountedUnits.Select(n => n.OccupancyState).ToList());

    public IReadOnlyList<SpaceDescendantRow> Descendants => SpaceTreeNodes.Descendants(SelectedNode);
}

public record SpaceDescendantRow(SpaceTreeNodeDto Node, string PathLabel);

public static class SpaceTreeNodes
{
    public static IEnumerable<SpaceTreeNodeDto> Flatten(SpaceTreeNodeDto node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var descendant in Flatten(child))
                yield return descendant;
    }

    public static List<SpaceTreeNodeDto>? FindPath(SpaceTreeNodeDto root, int id)
    {
        if (root.Id == id) return [root];
        foreach (var child in root.Children)
        {
            var path = FindPath(child, id);
            if (path == null) continue;
            path.Insert(0, root);
            return path;
        }
        return null;
    }

    public static IReadOnlyList<SpaceDescendantRow> Descendants(SpaceTreeNodeDto node)
    {
        var rows = new List<SpaceDescendantRow>();
        void Visit(SpaceTreeNodeDto current, string prefix)
        {
            foreach (var child in current.Children)
            {
                rows.Add(new SpaceDescendantRow(child, prefix));
                Visit(child, prefix.Length == 0 ? child.Name : $"{prefix} / {child.Name}");
            }
        }
        Visit(node, string.Empty);
        return rows;
    }
}

public record SpaceOccupancyBadgesModel(SpaceRootOccupancy Occupancy, bool IsActive);
public record SpaceCardModel(
    SpaceTreeNodeDto Node,
    int RootId,
    SpaceLeaseSummaryDto? Lease,
    bool CanViewLeases,
    bool CanCreateLease,
    bool CanCreateReservation,
    string? PathLabel = null)
{
    public string? TenantLabel => string.IsNullOrEmpty(Lease?.TenantLabel) ? null : Lease.TenantLabel;
    public bool IsExpiringSoon => Lease?.IsExpiringSoon == true;
    public bool ShowCreateLease => Node.IsActive && Node.Usage == SpaceUsage.Rentable && CanCreateLease;
    public bool ShowCreateReservation => Node.IsActive && Node.Usage == SpaceUsage.Reservable && CanCreateReservation;

    public string? LeaseHref => !CanViewLeases || Lease == null
        ? null
        : Lease.LeaseId is int leaseId ? $"/Lease/Details/{leaseId.ToHashId()}"
        : Lease.LeaseGroupId is int groupId ? $"/Lease/Group/{groupId.ToHashId()}"
        : null;
}

public class SpaceDeleteViewModel
{
    public int RootId { get; set; }
    public SpaceDetailDto Detail { get; set; } = null!;
    public SpaceDeletePreviewDto Preview { get; set; } = null!;
}

public class SpaceTypeFormViewModel
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; } = 1;
    public SpaceUsage DefaultUsage { get; set; } = SpaceUsage.Rentable;
    public List<int> DefaultAttributeIds { get; set; } = new();
    public List<SpaceAttributeDto> AttributeCandidates { get; set; } = new();
}

public class SpaceAttributeFormViewModel
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public AttributeDataType DataType { get; set; } = AttributeDataType.Text;
    public string? Options { get; set; }
}

public static class SpaceDisplay
{
    public const string FilterAll = "all";
    public const string FilterInactive = "inactive";
    public const string FilterExpiring = "expiring";

    public static string OccupancyKey(SpaceOccupancyState state) => state.ToString().ToLowerInvariant();

    public static string OccupancyKey(SpaceTreeNodeDto node)
        => node.IsActive && node.Usage == SpaceUsage.Rentable ? OccupancyKey(node.OccupancyState) : string.Empty;

    public static string UsageKey(SpaceUsage usage) => usage.ToString().ToLowerInvariant();

    public static decimal OccupiedPercent(IEnumerable<SpaceTreeNodeDto> nodes)
    {
        var rentable = nodes.Where(n => n.IsActive && n.Usage == SpaceUsage.Rentable).ToList();
        return rentable.Count == 0
            ? 0
            : Math.Round(100m * rentable.Count(n => n.OccupancyState == SpaceOccupancyState.Occupied) / rentable.Count);
    }

    public static string Usage(SpaceUsage usage) => usage switch
    {
        SpaceUsage.Rentable => "Kiralanabilir",
        SpaceUsage.Reservable => "Rezerve Edilebilir",
        _ => "Kiralanamaz"
    };

    public static string UsageBadge(SpaceUsage usage) => usage switch
    {
        SpaceUsage.Rentable => "badge-kirali",
        SpaceUsage.Reservable => "badge-surek",
        _ => "badge-bos"
    };

    public static string OccupancyText(SpaceOccupancyState state) => state switch
    {
        SpaceOccupancyState.Empty => "Boş",
        SpaceOccupancyState.PreAllocated => "Ön tahsisli",
        SpaceOccupancyState.PartiallyOccupied => "Kısmen dolu",
        _ => "Dolu"
    };

    public static string LeaseStatusText(LeaseListItemDto lease) => lease.Status switch
    {
        LeaseStatus.Draft => "Onay bekliyor",
        LeaseStatus.RevisionRequested => "Revizyon istendi",
        LeaseStatus.Terminated => "Feshedildi",
        LeaseStatus.Ended => "Sona erdi",
        _ => lease.IsActive ? "Aktif" : "Sona erdi"
    };

    public static string LeaseStatusBadge(LeaseListItemDto lease) => lease.Status switch
    {
        LeaseStatus.Draft or LeaseStatus.RevisionRequested => "badge-bos",
        LeaseStatus.Terminated => "badge-gecmis",
        LeaseStatus.Ended => "badge-bos",
        _ when !lease.IsActive => "badge-bos",
        _ => lease.IsExpiringSoon ? "badge-surek" : "badge-kirali"
    };

    public static string LeaseStatusLabel(LeaseListItemDto lease)
        => lease.Status == LeaseStatus.Active && lease.IsActive && lease.IsExpiringSoon ? "Süresi Dolmak Üzere" : LeaseStatusText(lease);

    public static string Duration(int minutes)
    {
        var hours = minutes / 60;
        var rest = minutes % 60;
        return hours == 0 ? $"{rest} dk" : rest == 0 ? $"{hours} sa" : $"{hours} sa {rest} dk";
    }

    // Dolu alanda "Süresi doluyor" rozeti doluluğu da söyler; ayrıca "Dolu" gösterilmez.
    public static bool ShowOccupancyBadge(SpaceOccupancyState state, bool isExpiringSoon)
        => !(isExpiringSoon && state == SpaceOccupancyState.Occupied);

    public static string OccupancyBadge(SpaceOccupancyState state) => state switch
    {
        SpaceOccupancyState.Empty => "badge-doluluk-bos",
        SpaceOccupancyState.PreAllocated => "badge-doluluk-on-tahsis",
        SpaceOccupancyState.PartiallyOccupied => "badge-doluluk-kismen",
        _ => "badge-doluluk-dolu"
    };

    public static string DataType(AttributeDataType type) => type switch
    {
        AttributeDataType.Text => "Metin",
        AttributeDataType.Number => "Sayı",
        AttributeDataType.Boolean => "Evet/Hayır",
        _ => "Liste"
    };

    public static string Method(CalculationMethod method) => method == CalculationMethod.M2 ? "m² başına" : "Sabit tutar";

    public static string HistoryField(SpaceHistoryField field) => field switch
    {
        SpaceHistoryField.Created => "Oluşturuldu",
        SpaceHistoryField.Type => "Tür",
        SpaceHistoryField.Name => "Ad",
        SpaceHistoryField.Parent => "Üst alan",
        SpaceHistoryField.Area => "Yüzölçümü",
        SpaceHistoryField.Usage => "Kullanım",
        SpaceHistoryField.PreAllocatable => "Ön tahsis",
        SpaceHistoryField.Shared => "Paylaşımlı",
        SpaceHistoryField.ChildDeleted => "Alt alan silindi",
        _ => "Durum"
    };

    public static string Violation(SpaceChangeViolation violation) => KiraTakip.Services.Spaces.SpaceViolationMessages.Message(violation);

    public static string Warning(SpaceChangeWarning warning) => warning switch
    {
        SpaceChangeWarning.ChildrenAreaExceedsParent => "Alt alanların toplam m²'si üst alanın m²'sini aşıyor.",
        _ => "Uyarı."
    };
}

public record SpaceFieldsModel(SpaceFormViewModel Form, IReadOnlyList<SpaceTypeDto> Types, bool ShowAddress, bool IsEdit, bool AreaLocked = false);
