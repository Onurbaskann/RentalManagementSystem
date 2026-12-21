using KiraTakip.Domain.Leases;
using KiraTakip.Models.Enums;

namespace KiraTakip.ExcelAktarim.Desis;

public static class DesisTufeChain
{
    public const decimal ToleranceUnit = 0.01m;

    public static IReadOnlyList<DesisTufeStep> Build(
        decimal baseTotal, int pointCount, IReadOnlyList<(DateTime Anniversary, int Year, int Month, decimal Percent)> steps)
    {
        var points = DesisSpacePlanner.SplitRent(baseTotal, pointCount).ToArray();
        var factor = 1m;
        var result = new List<DesisTufeStep>();
        foreach (var step in steps)
        {
            factor *= 1 + step.Percent / 100m;
            for (var i = 0; i < points.Length; i++)
                points[i] = TufeIncreasePolicy.Apply(points[i], step.Percent);

            var expected = Math.Round(baseTotal * factor, 2, MidpointRounding.AwayFromZero);
            result.Add(new DesisTufeStep(step.Anniversary, step.Year, step.Month, step.Percent, points.ToArray(), expected));
        }

        return result;
    }
}

public static class DesisLeasePlanner
{
    public static BillingPeriod? ParsePeriod(string? text)
        => DesisValue.Normalize(text) switch
        {
            "3 AYLIK" => BillingPeriod.Quarterly,
            "YILLIK" => BillingPeriod.Yearly,
            "AYLIK" => BillingPeriod.Monthly,
            _ => null
        };

    public static bool IsTry(string? currency)
        => DesisValue.Normalize(currency) is "TRY" or "TL" or "₺";

    public static DesisLeasePlan Build(
        IEnumerable<DesisContractRow> contracts,
        IEnumerable<DesisPlaceRow> places,
        DesisSpacePlan spaces,
        DesisTenantPlan tenants,
        IEnumerable<DesisRentChangeRow> rentChanges,
        IEnumerable<DesisCpiRateRow> cpiRates,
        DateTime today,
        IEnumerable<DesisChargeRow>? charges = null)
    {
        var plan = new DesisLeasePlan();
        foreach (var group in (charges ?? []).Where(c => ImportRules.TextComparer.Equals(c.ChargeType, DesisConstants.ChargeTypeInvoice)).GroupBy(c => c.ContractId))
            plan.Report.Add(new(DesisReportCategory.Excluded, $"Sözleşme {group.Key}", $"{group.Count()} fatura borcu aktarılmaz (G6).", DesisReportTopic.ExcludedCharge));
        var placeByContract = places.Where(p => p.ContractId is not null)
            .GroupBy(p => p.ContractId!.Value).ToDictionary(g => g.Key, g => g.First());
        var changesByContract = rentChanges.Where(c => c.ContractId is not null)
            .GroupBy(c => c.ContractId!.Value).ToDictionary(g => g.Key, g => g.ToList());
        var rates = new Dictionary<(int, int), decimal>();
        foreach (var rate in cpiRates.Where(r => r.Year is not null && r.Month is not null && r.Percent is not null && r.Active != false))
            rates.TryAdd((rate.Year!.Value, rate.Month!.Value), rate.Percent!.Value);

        foreach (var contract in contracts)
        {
            if (contract.Id is not { } id)
            {
                plan.Report.Add(new(DesisReportCategory.Rejected, $"Sözleşme satırı {contract.RowNumber}", "Kayıt ID okunamadı."));
                continue;
            }

            var leaseReport = new List<DesisReportLine>();
            var reason = Evaluate(contract, id, placeByContract, spaces, tenants, changesByContract, rates, today, leaseReport, out var lease);
            if (lease is not null)
            {
                plan.Leases.Add(lease);
                plan.Report.AddRange(leaseReport);
                continue;
            }

            var category = DesisConstants.ExcludedMonthlyContracts.Contains(id) || DesisConstants.ExcludedSpecialContracts.Contains(id)
                ? DesisReportCategory.Excluded
                : DesisReportCategory.Rejected;
            plan.Excluded.Add(new(id, reason));
            plan.Report.Add(new(category, $"Sözleşme {id}", reason, DesisReportTopic.ExcludedLease));
        }

        return plan;
    }

    private static string Evaluate(
        DesisContractRow contract,
        int id,
        IReadOnlyDictionary<int, DesisPlaceRow> placeByContract,
        DesisSpacePlan spaces,
        DesisTenantPlan tenants,
        IReadOnlyDictionary<int, List<DesisRentChangeRow>> changesByContract,
        IReadOnlyDictionary<(int, int), decimal> rates,
        DateTime today,
        List<DesisReportLine> report,
        out DesisPlannedLease? lease)
    {
        lease = null;
        var subject = $"Sözleşme {id}";

        if (DesisConstants.ExcludedMonthlyContracts.Contains(id)) return "Aylık dönem yapısı sisteme uymuyor; aktarılmadı, elle girilecek.";
        if (DesisConstants.ExcludedSpecialContracts.Contains(id)) return "İrtifak/inşaat özel düzeni; görüşülecek, şimdilik aktarılmadı.";
        if (!ImportRules.TextComparer.Equals(contract.Status, DesisConstants.ActiveStatus)) return $"Beklenmeyen durum '{contract.Status}' (Etkin değil); aktarılmadı.";
        if (contract.TerminationDate is not null) return "Fesih tarihi dolu; aktarılmadı.";
        if (contract.StartDate is not { } start || contract.EndDate is not { } end) return "Başlangıç veya bitiş tarihi okunamadı.";
        if (end <= start) return "Bitiş tarihi başlangıçtan sonra değil.";
        if (!IsTry(contract.Currency)) return $"Para birimi '{contract.Currency}' TRY değil.";
        if (ParsePeriod(contract.PaymentPeriod) is not { } period) return $"Kira ödeme dönemi tanınmıyor ('{contract.PaymentPeriod}').";
        if (contract.BaseRent is not { } baseRent || baseRent <= 0) return "Baz kira bedeli okunamadı veya sıfır.";
        if (!placeByContract.TryGetValue(id, out var place)) return "Taşınmaz satırı bulunamadı.";
        if (place.VatRate is not { } vat) return "KDV oranı okunamadı.";
        if (!tenants.TenantKeyByContract.TryGetValue(id, out var tenantKey)) return "Kiracı aktarılmadı veya bulunamadı.";
        if (!spaces.LeafKeysByContract.TryGetValue(id, out var leaves) || leaves.Count == 0) return "Yer aktarılmadı veya bulunamadı.";

        if (place.RentExVat is { } placeRent && placeRent != baseRent)
            report.Add(new(DesisReportCategory.Difference, subject, "Sözleşmedeki baz kira ile taşınmaz satırındaki KDV hariç kira farklı; sözleşmedeki alındı."));

        var steps = new List<(DateTime Anniversary, int Year, int Month, decimal Percent)>();
        var anniversaries = new HashSet<DateTime>();
        foreach (var change in changesByContract.TryGetValue(id, out var list) ? list : new List<DesisRentChangeRow>())
        {
            if (change.ParseError is not null) return $"Kira değişikliği (kayıt {change.RecordId}): {change.ParseError}";
            foreach (var increase in change.Increases)
            {
                var anniversary = increase.On.Date;
                if (!IsAnniversary(start, end, anniversary))
                    return $"TÜFE artışı ({anniversary:dd.MM.yyyy}) sözleşme yıldönümüne denk gelmiyor.";
                if (!anniversaries.Add(anniversary))
                {
                    report.Add(new(DesisReportCategory.Excluded, subject, $"{anniversary:dd.MM.yyyy} için ikinci TÜFE artışı atlandı."));
                    continue;
                }

                var (year, month) = TufeIncreasePolicy.ReferenceMonth(anniversary);
                if ((year, month) != (increase.ReferenceYear, increase.ReferenceMonth))
                    report.Add(new(DesisReportCategory.Difference, subject, $"{anniversary:dd.MM.yyyy} artışının DESİS referans ayı {increase.ReferenceMonth:00}/{increase.ReferenceYear}; sistem kuralı {month:00}/{year}."));
                if (!rates.TryGetValue((increase.ReferenceYear, increase.ReferenceMonth), out var percent))
                    return $"{increase.ReferenceMonth:00}/{increase.ReferenceYear} TÜFE oranı yok (yıldönümü {anniversary:dd.MM.yyyy}).";
                if (percent != increase.Percent)
                    report.Add(new(DesisReportCategory.Difference, subject, $"{anniversary:dd.MM.yyyy} artışında DESİS oranı {increase.Percent} ile TÜFE Oranları sayfası {percent} farklı; sayfadaki alındı."));
                steps.Add((anniversary, increase.ReferenceYear, increase.ReferenceMonth, percent));
            }
        }

        steps.Sort((a, b) => a.Anniversary.CompareTo(b.Anniversary));
        if (steps.Count > 0 && DesisConstants.SpecialContracts.ContainsKey(id))
            return "Özel düzen sözleşmesinde TÜFE artışı var; açıklama TÜFE'yi kapalı varsayıyor, aktarılmadı.";
        var pointCount = leaves.Count;
        var chain = DesisTufeChain.Build(baseRent, pointCount, steps);
        foreach (var step in chain.Where(s => s.Difference != 0))
        {
            report.Add(new(
                DesisReportCategory.Difference, subject,
                $"{step.Anniversary:dd.MM.yyyy} TÜFE adımı: adım adım hesap ile DESİS tek yuvarlaması arasında {step.Difference:0.00} fark" +
                (step.WithinTolerance ? " (eşik içinde)." : " (eşiği aşıyor).")));
        }

        if (chain.Count > 0)
        {
            var limit = end < today ? end : today;
            for (var k = 1; ; k++)
            {
                var anniversary = TufeIncreasePolicy.NextAnniversary(start, k - 1);
                if (anniversary > limit) break;
                if (!anniversaries.Contains(anniversary))
                    report.Add(new(DesisReportCategory.Info, subject, $"{anniversary:dd.MM.yyyy} yıldönümünde TÜFE artışı girilmemiş; bekliyor görünecek."));
            }
        }

        var special = DesisConstants.SpecialContracts.GetValueOrDefault(id);
        string? description = special is not null
            ? DesisSpecialLeaseDescription.Build(special, start, end, period, baseRent, vat, contract.Description, place.Notes)
            : contract.SignDate is { } sign && sign.Date != start.Date
                ? DesisConstants.SignDateNotePrefix + sign.ToString(DesisConstants.SignDateFormat)
                : null;

        lease = new DesisPlannedLease
        {
            ContractId = id,
            TenantKey = tenantKey,
            SpaceKeys = leaves,
            StartDate = start,
            EndDate = end,
            BillingPeriod = period,
            DueDateRuleType = DueDateRuleType.PeriodStartOffset,
            DueDay = 1,
            Description = description,
            IsTufeIncreaseEnabled = chain.Count > 0,
            PerformanceBondAmount = contract.PerformanceBond is > 0 ? contract.PerformanceBond : null,
            VatRatePercent = vat,
            BasePeriodRent = baseRent,
            BasePointRents = DesisSpacePlanner.SplitRent(baseRent, pointCount),
            TufeSteps = chain,
            ExpectEnded = end < today,
            Special = special
        };

        if (lease.ExpectEnded)
            report.Add(new(DesisReportCategory.Info, subject, "Bitişi geçmiş; aktarım sonunda Ended yapılacak."));
        return string.Empty;
    }

    private static bool IsAnniversary(DateTime start, DateTime end, DateTime date)
    {
        for (var k = 1; ; k++)
        {
            var anniversary = TufeIncreasePolicy.NextAnniversary(start, k - 1);
            if (anniversary > end || anniversary > date) return false;
            if (anniversary == date) return true;
        }
    }
}
