using KiraTakip.Models.Enums;

namespace KiraTakip.ExcelAktarim.Desis;

public enum DesisReportCategory
{
    Info,
    Excluded,
    Assumption,
    Truncated,
    Placeholder,
    Difference,
    Rejected
}

public enum DesisReportTopic
{
    General,
    DistrictAssumed,
    MultiDistrict,
    AreaUnknown,
    Truncated,
    PlaceholderTenant,
    ExcludedLease,
    ExcludedCharge,
    DuplicateCode,
    Tender
}

public sealed record DesisReportLine(
    DesisReportCategory Category, string Subject, string Message, DesisReportTopic Topic = DesisReportTopic.General);

public static class DesisConstants
{
    public const string MissingMarker = ImportConstants.MissingMarker;
    public const string DefaultCity = "İzmir";
    public const string DefaultDistrictName = "Bornova";
    public const string TenantCategoryCode = "KIRACI";
    public const string TenantCategoryName = "Kiracı";
    public const string SectorCode = ImportConstants.MissingCategoryCode;
    public const string OwnershipTypeCode = "MULKIYET";
    public const string OwnershipTypeName = "Mülkiyet";
    public const string DistrictTypeCode = "ILCE";
    public const string DistrictTypeName = "İlçe";
    public const string DocumentTypeName = "Sözleşme ve Ekleri";
    public const string DocumentExtension = "pdf";
    public const int DocumentMaxBytes = 5 * 1024 * 1024;
    public const string CafeTypeName = "Kafe ve Kantin";
    public const string DistrictCafeTypeName = "İlçeler Kafe ve Kantin";
    public const string PlaceholderTaxPrefix = "EKSIK-SATIR";
    public const string UnknownAreaNote = "m² bilinmiyor";
    public const decimal UnknownAreaPlaceholder = 1m;
    public const decimal VatRatePercent = 20m;
    public const string ActiveStatus = "Etkin";
    public const string TufeReferenceName = "TÜFE";
    public const string SignDateNotePrefix = "İmza tarihi: ";
    public const string SignDateFormat = "dd.MM.yyyy";

    public static readonly IReadOnlyList<string> MultiPointCodes =
        ["E.Ü.227", "E.Ü.228", "E.Ü.231", "HAZ.234", "HAZ.216", "HAZ.250", "HAZ.230", "E.Ü.235"];

    public const string ChargeTypeRent = "Kira";
    public const string ChargeTypeInvoice = "Fatura";
    public const string ChargeStatusOpen = "Açık";
    public const string ChargeStatusPaid = "Ödendi";
    public const string ChargeStatusOverdue = "Vadesi geçti";
    public const string ChargeStatusReconciliation = "Mutabakat bekliyor";
    public const string ChargeStatusPartial = "Kısmen ödendi";
    public const string PaymentStatusApproved = "Onaylandı";

    public const string DocumentMimeType = "application/pdf";
    public const string DocumentFallbackName = "sozlesme";
    public const int DocumentNameMaxLength = 255;
    public const int DocumentExtensionMaxLength = 6;
    public const int ExpireBatchSize = 100;
    public const string RetryFolder = "yeniden-deneme";
    public const string PaymentUnapprovedNote =
        "DESİS aktarımı: Bu ödeme, aktarım için verilen DESİS dosyasında 'Mutabakat bekliyor' durumunda olduğu için onaylanmadan aktarılmıştır. Mutabakat tamamlanınca onaylanmalıdır.";
    public const string PaymentSplitNoteFormat = "DESİS aktarımı: Tek havalenin {0} borca dağıtılmış parçasıdır.";
    public const string PaymentUnapprovedReason = "Mutabakat bekliyor; onaysız aktarıldı (G5).";
    public const string ExpiredReason = "Bitiş tarihi geçmiş; Ended yapıldı (S12).";

    public static readonly IReadOnlySet<int> ExcludedMonthlyContracts = new HashSet<int> { 101 };
    public static readonly IReadOnlySet<int> ExcludedSpecialContracts = new HashSet<int> { 113 };

    // İrtifak/inşaat özel düzeni: DESİS'te borç ve ödeme yok. Tüm dönemler için borç oluşturulur, karşılaştırma ve ödeme aktarımı atlanır (Onur, 2026-12-21).
    public static readonly IReadOnlyDictionary<int, DesisSpecialContract> SpecialContracts = new Dictionary<int, DesisSpecialContract>
    {
        [111] = new(111, BlockCount: 2, Commission: new DesisCommissionCharge(
            382_350.15m, new DateTime(2017, 1, 18), new DateTime(2019, 4, 16), new DateTime(2019, 4, 16))),
        [112] = new(112),
        [114] = new(114),
        [115] = new(115)
    };

    public const string CommissionChargeTypeName = "Takdir Komisyonu Kullanım Bedeli";
}

public sealed record DesisCommissionCharge(decimal Amount, DateTime From, DateTime To, DateTime DueDate)
{
    public int Days => (To.Date - From.Date).Days + 1;
}

public sealed record DesisSpecialContract(int ContractId, int? BlockCount = null, DesisCommissionCharge? Commission = null);

public static class DesisAttributeNames
{
    public const string PaftaCode = "PAFTA";
    public const string AdaCode = "ADA";
    public const string ParselCode = "PARSEL";
    public const string OpenAreaCode = "ACIK_M2";
    public const string ClosedAreaCode = "KAPALI_M2";
    public const string UnknownAreaCode = "M2_BILINMIYOR";
    public const string LocationCode = "KONUM";

    public const string Pafta = "Pafta";
    public const string Ada = "Ada";
    public const string Parsel = "Parsel";
    public const string OpenArea = "Açık alan (m²)";
    public const string ClosedArea = "Kapalı alan (m²)";
    public const string UnknownArea = "m² bilinmiyor";
    public const string Location = "Konum";
}

public sealed record DesisAttributeDef(string Code, string Name, AttributeDataType DataType);

public sealed record DesisSpaceTypeDef(string Code, string Name, SpaceUsage DefaultUsage);

public sealed record DesisRatePlan(string Name, int? Year, int? Month, decimal Percent, bool IsActive);

public sealed record DesisDocumentTypeDef(string Name, string Extension, int MaxBytes, bool Required);

public sealed class DesisCatalogPlan
{
    public required string TenantCategoryCode { get; init; }
    public required string TenantCategoryName { get; init; }
    public required string SectorCode { get; init; }
    public required string SectorName { get; init; }
    public List<DesisSpaceTypeDef> SpaceTypes { get; } = [];
    public List<DesisAttributeDef> Attributes { get; } = [];
    public List<DesisRatePlan> CpiRates { get; } = [];
    public decimal RequiredVatRatePercent { get; init; }
    public required DesisDocumentTypeDef DocumentType { get; init; }
    public List<DesisReportLine> Report { get; } = [];
}

public sealed class DesisPlannedSpace
{
    public required string Key { get; init; }
    public required string Code { get; init; }
    public required string Name { get; init; }
    public string? ParentKey { get; init; }
    public required string TypeName { get; init; }
    public required SpaceUsage Usage { get; set; }
    public required int Depth { get; init; }
    public decimal Area { get; set; }
    public string? City { get; init; }
    public bool IsDistrictAssumed { get; init; }
    public int? SourceContractId { get; init; }
    public Dictionary<string, string> Attributes { get; } = new(StringComparer.Ordinal);
}

public sealed class DesisSpacePlan
{
    public List<DesisPlannedSpace> Spaces { get; } = [];
    public Dictionary<int, List<string>> LeafKeysByContract { get; } = [];
    public Dictionary<int, string> InventoryCodeByContract { get; } = [];
    public Dictionary<string, string> InventoryCodeByPlaceCode { get; } = [];
    public List<DesisReportLine> Report { get; } = [];
}

public enum DesisTenantKind { Tuzel = 1, Gercek = 2 }

public sealed class DesisPlannedTenant
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required DesisTenantKind Kind { get; init; }
    public string? TaxNo { get; init; }
    public bool IsPlaceholderTaxNo { get; init; }
    public string? TaxOffice { get; init; }
    public required string Phone { get; init; }
    public string? Email { get; init; }
    public required string Address { get; init; }
    public List<int> ContractIds { get; } = [];
    public List<string> MergedVariants { get; } = [];
}

public sealed record DesisTenantInput(
    string Name, string? TaxNo, string? TaxOffice, string Phone, string Email, string Address, DesisTenantKind Kind);

public sealed class DesisTenantPlan
{
    public List<DesisPlannedTenant> Tenants { get; } = [];
    public Dictionary<int, string> TenantKeyByContract { get; } = [];
    public List<DesisReportLine> Report { get; } = [];
}

public sealed record DesisTufeStep(
    DateTime Anniversary,
    int ReferenceYear,
    int ReferenceMonth,
    decimal RatePercent,
    IReadOnlyList<decimal> PointRents,
    decimal ExpectedTotal)
{
    public decimal SystemTotal => PointRents.Sum();
    public decimal Difference => SystemTotal - ExpectedTotal;
    public bool WithinTolerance => Math.Abs(Difference) <= DesisTufeChain.ToleranceUnit * PointRents.Count;
}

public sealed class DesisPlannedLease
{
    public required int ContractId { get; init; }
    public required string TenantKey { get; init; }
    public required IReadOnlyList<string> SpaceKeys { get; init; }
    public required DateTime StartDate { get; init; }
    public required DateTime EndDate { get; init; }
    public required BillingPeriod BillingPeriod { get; init; }
    public required DueDateRuleType DueDateRuleType { get; init; }
    public required int DueDay { get; init; }
    public string? Description { get; init; }
    public required bool IsTufeIncreaseEnabled { get; init; }
    public decimal? PerformanceBondAmount { get; init; }
    public required decimal VatRatePercent { get; init; }
    public required decimal BasePeriodRent { get; init; }
    public required IReadOnlyList<decimal> BasePointRents { get; init; }
    public required IReadOnlyList<DesisTufeStep> TufeSteps { get; init; }
    public required bool ExpectEnded { get; init; }
    public DesisSpecialContract? Special { get; init; }
}

public sealed record DesisExcludedLease(int ContractId, string Reason);

public sealed class DesisLeasePlan
{
    public List<DesisPlannedLease> Leases { get; } = [];
    public List<DesisExcludedLease> Excluded { get; } = [];
    public List<DesisReportLine> Report { get; } = [];
}
