using System.Globalization;

namespace KiraTakip.ExcelAktarim;

public enum SpaceKind { Building, Storey, Office, OpenOffice, Incubation, Restaurant, Storage, Lab, Workshop, Desk }

public sealed record BuildingDef(string ExcelName, string Code, int Order, bool PerUnitAddress, string? SingleLetterCode);

public sealed record FloorDef(string ExcelName, string Code, int Order);

public sealed record SpaceTypeDef(SpaceKind Kind, string Code, string Name, bool PreAllocatable);

public sealed record CategoryDef(string ExcelValue, string Code, string Name);

public sealed record ExcludedUnit(string BuildingName, string FloorName, string Code, string Reason);

public sealed record SharedUnit(string BuildingName, string FloorName, string Code);

public static class ImportConstants
{
    public const string AuditUser = "excel-aktarim";
    public const string MissingMarker = "AKTARIM-EKSİK";
    public const string MissingCategoryCode = "AKTARIM_EKSIK";
    public const string SheetName = "Sayfa1";
    public const string EmailDomain = "aktarim.invalid";
    public const string MissingTaxNoPrefix = "0000";
    public const string SumDescription = "AKTARIM: m² alt alanların toplamı";
    public const string SharedDescription = "AKTARIM: Excel'de aynı kod birden çok firma satırında; paylaşımlı, m² TOPLAM BRÜT";
    public const string ApproveWord = "EVET";
    public const int MaxCodeLength = 50;
    public const int MaxSpaceNameLength = 200;
    public const int MaxTenantNameLength = 200;
    public const int MaxPhoneLength = 30;
    public const int ColumnCount = 20;

    public const int ColBuilding = 0;
    public const int ColFloor = 1;
    public const int ColType = 2;
    public const int ColAddress = 3;
    public const int ColUnitNo = 5;
    public const int ColTotalGross = 10;
    public const int ColRentableGross = 11;
    public const int ColFirm = 12;
    public const int ColPhone = 17;
    public const int ColTenantType = 18;
}

public static class ImportRules
{
    public static readonly StringComparer TextComparer =
        StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);

    public static readonly IReadOnlyList<BuildingDef> Buildings =
    [
        new("İbni Sina (A Blok)", "A", 1, false, "A"),
        new("Ali Kuşçu (B Blok)", "B", 2, false, null),
        new("Biruni (Ebiltem)", "BIRUNI", 3, false, null),
        new("Uluğ Bey (İnci)", "ULUGBEY", 4, false, null),
        new("Piri Reis (Konteyner)", "PIRIREIS", 5, true, null)
    ];

    public static readonly IReadOnlyList<FloorDef> Floors =
    [
        new("Bodrum", "BODRUM", 1),
        new("Zemin", "ZEMIN", 2),
        new("1. Kat", "1", 3),
        new("2. Kat", "2", 4),
        new("3. Kat", "3", 5),
        new("4. Kat", "4", 6),
        new("5. Kat", "5", 7)
    ];

    public static readonly IReadOnlyDictionary<string, SpaceKind> ExcelTypes =
        new Dictionary<string, SpaceKind>(TextComparer)
        {
            ["Ofis"] = SpaceKind.Office,
            ["Açık Ofis"] = SpaceKind.OpenOffice,
            ["Kuluçka"] = SpaceKind.Incubation,
            ["Restoran"] = SpaceKind.Restaurant,
            ["Depo"] = SpaceKind.Storage,
            ["Lab"] = SpaceKind.Lab,
            ["Atölye"] = SpaceKind.Workshop
        };

    public static readonly IReadOnlyList<SpaceTypeDef> SpaceTypes =
    [
        new(SpaceKind.Building, "BINA", "Bina", false),
        new(SpaceKind.Storey, "KAT", "Kat", false),
        new(SpaceKind.Office, "OFIS", "Ofis", true),
        new(SpaceKind.OpenOffice, "ACIK_OFIS", "Açık Ofis", false),
        new(SpaceKind.Desk, "MASA", "Masa", true),
        new(SpaceKind.Storage, "DEPO", "Depo", false),
        new(SpaceKind.Incubation, "KULUCKA", "Kuluçka", false),
        new(SpaceKind.Restaurant, "RESTORAN", "Restoran", false),
        new(SpaceKind.Lab, "LAB", "Lab", false),
        new(SpaceKind.Workshop, "ATOLYE", "Atölye", false)
    ];

    public static readonly IReadOnlyList<CategoryDef> Categories =
    [
        new("GİRİŞİMCİ", "GIRISIMCI", "Girişimci"),
        new("KULUÇKA", "KULUCKA", "Kuluçka"),
        new("TİCARİ", "TICARI", "Ticari")
    ];

    public static readonly CategoryDef MissingCategory =
        new(string.Empty, ImportConstants.MissingCategoryCode, ImportConstants.MissingMarker);

    public static readonly IReadOnlyList<ExcludedUnit> ExcludedUnits =
    [
        new("Ali Kuşçu (B Blok)", "3. Kat", "63", "veri tutarsız (63/iç kapı 64)")
    ];

    public static readonly IReadOnlyList<SharedUnit> SharedUnits =
    [
        new("Ali Kuşçu (B Blok)", "2. Kat", "38")
    ];

    public static bool IsSharedUnit(BuildingDef building, FloorDef floor, string code)
        => SharedUnits.Any(s =>
            TextComparer.Equals(s.BuildingName, building.ExcelName)
            && TextComparer.Equals(s.FloorName, floor.ExcelName)
            && TextComparer.Equals(s.Code, code));

    public static SpaceTypeDef TypeOf(SpaceKind kind) => SpaceTypes.First(t => t.Kind == kind);

    public static BuildingDef? FindBuilding(string text)
        => Buildings.FirstOrDefault(b => TextComparer.Equals(b.ExcelName, text));

    public static FloorDef? FindFloor(string text)
        => Floors.FirstOrDefault(f => TextComparer.Equals(f.ExcelName, text));

    public static CategoryDef? FindCategory(string text)
        => Categories.FirstOrDefault(c => TextComparer.Equals(c.ExcelValue, text));

    public static string? FindExcludedReason(BuildingDef building, FloorDef floor, string code)
        => ExcludedUnits.FirstOrDefault(e =>
            TextComparer.Equals(e.BuildingName, building.ExcelName)
            && TextComparer.Equals(e.FloorName, floor.ExcelName)
            && TextComparer.Equals(e.Code, code))?.Reason;
}
