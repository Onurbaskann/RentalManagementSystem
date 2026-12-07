using KiraTakip.Data;
using KiraTakip.Domain.Reporting;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Report;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Repositories.Reports;

// Gelir raporunun beş bloğu (K33/K49/K56): kalem + detay + onaylı ödeme projeksiyonu bellekte alan payına bölünür,
// sonra kapsam (kök yolları) ve alan filtresi (seçilen alanın alt ağacı) uygulanır. Rapor fatura açma yetkisi aramaz.
// Sözleşmeli kalemde pay detaydan (LeaseArea.Space); sözleşmesiz kalemde (elle borç/rezervasyon) Charge.Space tek alan, tamamı.
// Detaysız sözleşmeli kalem tek "alansız" paydır: yalnız global ve filtresiz toplamda görünür.
internal sealed class RevenueShareReportQueries(ApplicationDbContext ctx)
{
    // Hiçbir alan yoluyla eşleşmeyen önek (yollar "/" ile başlar): bulunamayan filtre alanı boş sonuç verir.
    private const string NoMatchPrefix = "!";

    private sealed record SharePart(decimal Weight, string? Path);

    private sealed class ShareLine(
        int id,
        int chargeId,
        DateTime periodStart,
        DateTime dueDate,
        ChargeSourceType sourceType,
        decimal totalAmount,
        decimal paidAmount,
        IReadOnlyList<SharePart> parts)
    {
        public int Id { get; } = id;
        public int ChargeId { get; } = chargeId;
        public DateTime PeriodStart { get; } = periodStart;
        public DateTime DueDate { get; } = dueDate;
        public ChargeSourceType SourceType { get; } = sourceType;
        public decimal TotalAmount { get; } = totalAmount;
        public decimal PaidAmount { get; } = paidAmount;
        public IReadOnlyList<SharePart> Parts { get; } = parts;
        public IReadOnlyList<decimal> Weights { get; } = parts.Select(part => part.Weight).ToList();
    }

    private sealed record PaymentRow(int LineId, decimal Amount, int PaymentYear);

    private sealed class Visibility(SpaceAccessScope scope, string? prefix)
    {
        public bool Match(string? path)
            => path == null
                ? scope.HasGlobalAccess && prefix == null
                : scope.Includes(path) && (prefix == null || path.StartsWith(prefix, StringComparison.Ordinal));

        public bool HasVisiblePart(ShareLine line) => line.Parts.Any(part => Match(part.Path));

        // Beklenen pay: kapsamdaki detayların Amount + KdvAmount toplamı (sözleşmesizde kalem toplamı).
        public decimal Expected(ShareLine line)
            => line.Parts.Where(part => Match(part.Path)).Sum(part => part.Weight);

        // Bir kovanın toplam tutarının kapsamdaki payı: kova tek seferde bölünür (K49).
        public decimal ShareOf(ShareLine line, decimal amount)
        {
            var shares = RevenueSharePolicy.Split(amount, line.Weights);
            var total = 0m;
            for (var i = 0; i < shares.Count; i++)
            {
                if (Match(line.Parts[i].Path))
                    total += shares[i];
            }
            return total;
        }

        // Gecikme payı: vadesi geçmiş ve açık bakiyeli kalemde beklenen pay - tahsil payı (kalemin tüm ödemeleri, mağazadan bağımsız).
        public decimal Overdue(ShareLine line, DateTime today)
            => line.DueDate < today && line.TotalAmount > line.PaidAmount
                ? Expected(line) - ShareOf(line, line.PaidAmount)
                : 0m;
    }

    public async Task<MonthlyCollectionReportDto> GetMonthlyAsync(
        GetMonthlyCollectionReportInput input,
        SpaceAccessScope scope)
    {
        var prefix = await ResolveFilterPrefixAsync(input.SpaceId);
        var visibility = new Visibility(scope, prefix);

        var activeLines = ScopedLines(scope, prefix, input.ChargeTypeId)
            .Where(lineItem => lineItem.Charge.Status != ChargeStatus.Cancelled);

        var availableYears = await activeLines
            .Select(lineItem => lineItem.Charge.PeriodStart.Year)
            .Distinct()
            .OrderByDescending(year => year)
            .ToListAsync();

        var lines = await LoadLinesAsync(activeLines.Where(lineItem => lineItem.Charge.PeriodStart.Year == input.Year));
        var visibleLines = lines.Where(visibility.HasVisiblePart).ToList();

        var rows = visibleLines
            .GroupBy(line => line.PeriodStart.Month)
            .Select(group =>
            {
                var overdueByLine = group
                    .Select(line => (line.ChargeId, Amount: visibility.Overdue(line, input.Today)))
                    .ToList();
                return new MonthlyCollectionReportRowDto
                {
                    Month = group.Key,
                    ChargeCount = group.Select(line => line.ChargeId).Distinct().Count(),
                    ExpectedAmount = group.Sum(line => visibility.Expected(line)),
                    OverdueChargeCount = overdueByLine.Where(item => item.Amount > 0m).Select(item => item.ChargeId).Distinct().Count(),
                    OverdueAmount = overdueByLine.Sum(item => item.Amount)
                };
            })
            .ToList();

        var sourceTypeCounts = visibleLines
            .GroupBy(line => line.SourceType)
            .ToDictionary(group => group.Key, group => group.Select(line => line.ChargeId).Distinct().Count());

        return new MonthlyCollectionReportDto
        {
            Year = input.Year,
            Rows = rows,
            AvailableYears = availableYears,
            LeaseChargeCount = sourceTypeCounts.GetValueOrDefault(ChargeSourceType.Lease),
            ManualChargeCount = sourceTypeCounts.GetValueOrDefault(ChargeSourceType.Manual),
            ReservationChargeCount = sourceTypeCounts.GetValueOrDefault(ChargeSourceType.Reservation)
        };
    }

    public async Task<PriorYearsOverdueSummary> GetPriorYearsOverdueAsync(
        GetMonthlyCollectionReportInput input,
        SpaceAccessScope scope)
    {
        var prefix = await ResolveFilterPrefixAsync(input.SpaceId);
        var visibility = new Visibility(scope, prefix);

        // Yalnız açık bakiyeli, vadesi geçmiş kalemler yüklenir.
        var lines = await LoadLinesAsync(ScopedLines(scope, prefix, input.ChargeTypeId)
            .Where(lineItem => lineItem.Charge.Status != ChargeStatus.Cancelled
                && lineItem.Charge.PeriodStart.Year < input.Year
                && lineItem.Charge.DueDate < input.Today
                && lineItem.TotalAmount > lineItem.PaidAmount));

        var overdue = lines
            .Where(visibility.HasVisiblePart)
            .Select(line => (line.ChargeId, Amount: visibility.Overdue(line, input.Today)))
            .ToList();

        return new PriorYearsOverdueSummary(
            overdue.Where(item => item.Amount > 0m).Select(item => item.ChargeId).Distinct().Count(),
            overdue.Sum(item => item.Amount));
    }

    // Blok 2: tahakkuk dönemi ayı, o yılın tahakkukuna yapılan onaylı ödemeler (mağaza filtresi uygulanır).
    public async Task<List<MonthlyCollectionReportRowDto>> GetCollectedByMonthAsync(
        GetMonthlyCollectionReportInput input,
        SpaceAccessScope scope)
    {
        var (visibility, lines, payments) = await LoadPaymentBlockAsync(
            ApprovedPayments(input).Where(payment => payment.Charge.PeriodStart.Year == input.Year),
            input,
            scope);

        var byMonth = new SortedDictionary<int, MonthlyCollectionReportRowDto>();
        foreach (var bucket in payments.GroupBy(payment => payment.LineId))
        {
            var line = lines[bucket.Key];
            var share = visibility.ShareOf(line, bucket.Sum(payment => payment.Amount));
            if (share <= 0m)
                continue;

            var month = line.PeriodStart.Month;
            if (!byMonth.TryGetValue(month, out var row))
                byMonth[month] = row = new MonthlyCollectionReportRowDto { Month = month };
            row.CollectedAmount += share;
            row.CollectedPaymentCount += bucket.Count();
        }

        return byMonth.Values.ToList();
    }

    // Blok 3: seçilen tahakkuk yılı, ödeme tarihinin yılına göre kova (mağaza filtresi uygulanır).
    public async Task<List<ReportYearCountDto>> GetPaymentYearBreakdownAsync(
        GetMonthlyCollectionReportInput input,
        SpaceAccessScope scope)
    {
        var (visibility, lines, payments) = await LoadPaymentBlockAsync(
            ApprovedPayments(input).Where(payment => payment.Charge.PeriodStart.Year == input.Year),
            input,
            scope);

        var byYear = new SortedDictionary<int, int>();
        foreach (var bucket in payments.GroupBy(payment => (payment.LineId, payment.PaymentYear)))
        {
            var share = visibility.ShareOf(lines[bucket.Key.LineId], bucket.Sum(payment => payment.Amount));
            if (share > 0m)
                byYear[bucket.Key.PaymentYear] = byYear.GetValueOrDefault(bucket.Key.PaymentYear) + bucket.Count();
        }

        return byYear.Select(item => new ReportYearCountDto(item.Key, item.Value)).ToList();
    }

    // Blok 4: nakit bazlı — ödeme yılı seçilen yıl, tahakkuk yılına göre kova (mağaza filtresi uygulanır).
    public async Task<List<ReportYearAmountDto>> GetCashBasisByChargeYearAsync(
        GetMonthlyCollectionReportInput input,
        SpaceAccessScope scope)
    {
        var (visibility, lines, payments) = await LoadPaymentBlockAsync(
            ApprovedPayments(input).Where(payment => payment.PaymentDate.Year == input.Year),
            input,
            scope);

        var byYear = new SortedDictionary<int, (int Count, decimal Amount)>();
        foreach (var bucket in payments.GroupBy(payment => payment.LineId))
        {
            var line = lines[bucket.Key];
            var share = visibility.ShareOf(line, bucket.Sum(payment => payment.Amount));
            if (share <= 0m)
                continue;

            var current = byYear.GetValueOrDefault(line.PeriodStart.Year);
            byYear[line.PeriodStart.Year] = (current.Count + bucket.Count(), current.Amount + share);
        }

        return byYear.Select(item => new ReportYearAmountDto(item.Key, item.Value.Count, item.Value.Amount)).ToList();
    }

    private IQueryable<PaymentAllocation> ApprovedPayments(GetMonthlyCollectionReportInput input)
    {
        var query = ctx.PaymentAllocations.AsNoTracking()
            .Where(payment => payment.Status == PaymentStatus.Approved);

        if (input.StoreId.HasValue)
            query = query.Where(payment => payment.StoreAccount != null && payment.StoreAccount.StoreId == input.StoreId.Value);

        if (input.ChargeTypeId.HasValue)
            query = query.Where(payment => payment.ChargeLineItem.ChargeTypeId == input.ChargeTypeId.Value);

        return query;
    }

    private async Task<(Visibility Visibility, Dictionary<int, ShareLine> Lines, List<PaymentRow> Payments)> LoadPaymentBlockAsync(
        IQueryable<PaymentAllocation> payments,
        GetMonthlyCollectionReportInput input,
        SpaceAccessScope scope)
    {
        var prefix = await ResolveFilterPrefixAsync(input.SpaceId);
        var visibility = new Visibility(scope, prefix);

        var scopedLineIds = ChargeSpaceQueries
            .ApplyRevenueShareScope(ctx.ChargeLineItems.AsNoTracking(), scope, prefix)
            .Select(lineItem => lineItem.Id);
        payments = payments.Where(payment => scopedLineIds.Contains(payment.ChargeLineItemId));

        var rows = await payments
            .Select(payment => new PaymentRow(payment.ChargeLineItemId, payment.Amount, payment.PaymentDate.Year))
            .ToListAsync();

        var lineIds = payments.Select(payment => payment.ChargeLineItemId).Distinct();
        var lines = await LoadLinesAsync(ctx.ChargeLineItems.AsNoTracking().Where(lineItem => lineIds.Contains(lineItem.Id)));

        return (visibility, lines.ToDictionary(line => line.Id), rows);
    }

    private IQueryable<ChargeLineItem> ScopedLines(SpaceAccessScope scope, string? prefix, int? chargeTypeId)
    {
        var query = ChargeSpaceQueries.ApplyRevenueShareScope(ctx.ChargeLineItems.AsNoTracking(), scope, prefix);
        return chargeTypeId.HasValue
            ? query.Where(lineItem => lineItem.ChargeTypeId == chargeTypeId.Value)
            : query;
    }

    private async Task<string?> ResolveFilterPrefixAsync(int? spaceId)
    {
        if (!spaceId.HasValue)
            return null;

        var path = await ctx.Spaces.AsNoTracking()
            .Where(space => space.Id == spaceId.Value)
            .Select(space => space.Path)
            .FirstOrDefaultAsync();
        return string.IsNullOrEmpty(path) ? NoMatchPrefix : path;
    }

    private static async Task<List<ShareLine>> LoadLinesAsync(IQueryable<ChargeLineItem> query)
    {
        var rows = await query
            .Select(lineItem => new
            {
                lineItem.Id,
                lineItem.ChargeId,
                lineItem.Charge.PeriodStart,
                lineItem.Charge.DueDate,
                lineItem.Charge.SourceType,
                lineItem.Charge.LeaseId,
                lineItem.TotalAmount,
                lineItem.PaidAmount,
                ChargeSpacePath = lineItem.Charge.Space != null ? lineItem.Charge.Space.Path : null,
                Details = lineItem.Details
                    .OrderBy(detail => detail.LeaseAreaId)
                    .ThenBy(detail => detail.Id)
                    .Select(detail => new { detail.Amount, detail.KdvAmount, detail.LeaseArea.Space.Path })
                    .ToList()
            })
            .ToListAsync();

        return rows.Select(row =>
        {
            List<SharePart> parts;
            if (row.LeaseId == null)
                parts = [new SharePart(row.TotalAmount, row.ChargeSpacePath)];
            else if (row.Details.Count > 0)
                parts = row.Details.Select(detail => new SharePart(detail.Amount + detail.KdvAmount, detail.Path)).ToList();
            else
                parts = [new SharePart(row.TotalAmount, null)];

            return new ShareLine(
                row.Id, row.ChargeId, row.PeriodStart, row.DueDate, row.SourceType,
                row.TotalAmount, row.PaidAmount, parts);
        }).ToList();
    }
}
