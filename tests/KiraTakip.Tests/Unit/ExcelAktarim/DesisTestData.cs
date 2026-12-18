using KiraTakip.ExcelAktarim;
using KiraTakip.ExcelAktarim.Desis;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

internal static class DesisTestData
{
    public static DesisPlaceRow Place(
        int row,
        string name,
        string ownership = "HAZ",
        int? contract = null,
        string type = "Kafe ve Kantin",
        decimal? open = 100m,
        decimal? closed = null,
        decimal? rent = 1000m,
        decimal? vat = 20m,
        string pafta = "P1",
        string placeCode = "")
        => new(row, row, contract, placeCode, name, ownership, type, pafta, "A1", "S1", open, closed, rent, vat, "3 Aylık");

    public static DesisContractRow Contract(
        int id,
        DateTime start,
        DateTime end,
        decimal baseRent = 1000m,
        string period = "3 Aylık",
        string status = "Etkin",
        DateTime? sign = null,
        decimal? bond = null,
        string currency = "TRY")
        => new(id, id, string.Empty, string.Empty, status, period, baseRent, currency, sign, start, start, end, bond,
            string.Empty, null, string.Empty, string.Empty);

    public static DesisTenantRow Tenant(
        int contract,
        string taxNo,
        string title = "Test Kiraci A.S.",
        string taxOffice = "Test VD",
        string email = "a@test.invalid",
        string phone = "0 555 000 00 00",
        string address = "Test Adres")
        => new(contract, contract, title, taxNo, taxOffice, email, phone, address);

    public static DesisRentChangeRow RentChange(int record, int contract, params DesisTufeIncreaseRow[] increases)
        => new(record, record, contract, increases, null);

    public static DesisTufeIncreaseRow Inc(DateTime on, decimal percent, int? refYear = null, int? refMonth = null)
    {
        var reference = on.AddMonths(-1);
        return new(on, refYear ?? reference.Year, refMonth ?? reference.Month, percent);
    }

    public static DesisCpiRateRow Cpi(int year, int month, decimal percent, bool? active = true)
        => new(year * 100 + month, year, month, percent, active);

    public static (DesisSpacePlan Spaces, DesisTenantPlan Tenants) SinglePlace(
        int contractId, decimal rent = 1000m, decimal vat = 20m, IEnumerable<string>? multiPointCodes = null, string placeName = "HAZ.010 TEST YER")
    {
        var spaces = DesisSpacePlanner.Build([Place(1, placeName, contract: contractId, rent: rent, vat: vat)], multiPointCodes);
        var tenants = DesisTenantPlanner.Build([Tenant(contractId, "1234567890")]);
        return (spaces, tenants);
    }
}
