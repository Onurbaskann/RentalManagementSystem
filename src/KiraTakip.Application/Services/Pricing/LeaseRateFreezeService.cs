using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Leases;
using KiraTakip.Domain.Pricing;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Payments;
using KiraTakip.Repositories.Interfaces.Pricing;
using KiraTakip.Repositories.Interfaces.Tenants;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Payments;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Services.Leases;

namespace KiraTakip.Services.Pricing;

public class LeaseRateFreezeService(
    ILeaseRepository leaseRepository,
    ILeaseRateRepository leaseRateRepository,
    IChargeTypeRepository chargeTypeRepository,
    ITenantRepository tenantRepository,
    ISpaceRateResolver spaceRateResolver,
    IPaymentStoreRoutingRepository paymentStoreRoutingRepository,
    IBusinessClock clock,
    IOperationalPolicyProvider operationalPolicyProvider) : ILeaseRateFreezeService
{
    private const string RentRateMessage = "Ücretli sözleşme için pozitif bir kira bedeli tarifesi tanımlanmalıdır.";

    private sealed record EffectiveLine(
        LeaseRateFreezeLine Line,
        LeaseRateSource Source,
        CalculationMethod? Method,
        decimal? UnitValue,
        decimal? KdvRate);

    public async Task<LeaseRateFreezePlan> BuildPlanByIdAsync(BuildLeaseRateFreezePlanByIdInput input)
    {
        var lease = Guard.NotFound(
            await leaseRepository.GetWithAreasAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");
        return await BuildPlanAsync(new BuildLeaseRateFreezePlanInput(lease, input.EffectiveFrom, input.FreezeYear));
    }

    public async Task<LeaseRateFreezePlan> BuildPlanAsync(BuildLeaseRateFreezePlanInput input)
    {
        var tenant = Guard.NotFound(
            await tenantRepository.GetByIdAsync(input.Lease.TenantId),
            "Kiracı bulunamadı.",
            "Lease.TenantNotFound");
        var chargeTypes = (await chargeTypeRepository.GetActiveGenerationTypesAsync())
            .Where(type => LeaseBillingPolicy.ShouldIncludeChargeType(input.Lease.IsRentFree, type.Code))
            .ToList();
        var existing = await leaseRateRepository.GetAllForLeaseAsync(input.Lease.Id);
        var areas = input.Lease.Areas.OrderBy(area => area.Id).ToList();

        var lines = new List<LeaseRateFreezeLine>();
        foreach (var area in areas)
        {
            foreach (var type in chargeTypes)
            {
                var draft = !input.ReuseDraftRows ? null : existing.FirstOrDefault(rate =>
                    rate.LeaseAreaId == area.Id
                    && rate.ChargeTypeId == type.Id
                    && rate.EffectiveFrom == input.EffectiveFrom
                    && rate.Source == LeaseRateSource.LeaseSpecific
                    && rate.CalculationMethod != null && rate.UnitValue != null && rate.KdvRate != null);
                if (draft != null)
                {
                    lines.Add(CreateLine(area, type, input.Lease.IsRentFree, LeaseRateSource.LeaseSpecific,
                        draft.CalculationMethod, draft.UnitValue, draft.KdvRate, null, null, null));
                    continue;
                }

                var resolved = await spaceRateResolver.ResolveForFreezeAsync(
                    new ResolveSpaceRateForFreezeInput(area.SpaceId, tenant.TenantCategoryId, type.Id, input.FreezeYear));
                var periodNonRent = (input.Lease.BillingPeriod != BillingPeriod.Monthly || AnchoredMonthly)
                    && !string.Equals(type.Code, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase);
                lines.Add(resolved == null
                    ? CreateLine(area, type, input.Lease.IsRentFree, null, null, null, null, null, null, null)
                    : periodNonRent
                    ? CreateLine(area, type, input.Lease.IsRentFree, LeaseRateSource.NotCharged, null, null, null, null, null, null)
                    : CreateLine(area, type, input.Lease.IsRentFree, resolved.Source,
                        resolved.CalculationMethod, ToPeriodAmount(resolved.UnitValue, input.Lease), resolved.KdvRate,
                        resolved.SourceSpaceId, resolved.SourceSpaceRateId, resolved.SourceRateScheduleId));
            }
        }

        return new LeaseRateFreezePlan(
            input.Lease.Id,
            input.Lease.TenantId,
            tenant.TenantCategoryId,
            input.Lease.IsRentFree,
            input.Lease.StartDate,
            input.EffectiveFrom,
            input.FreezeYear,
            areas.Select(area => new LeaseRateFreezeArea(
                area.Id, area.SpaceId, area.SnapshotName, area.SnapshotPath, area.RentedArea, area.SnapshotArea)).ToList(),
            lines,
            input.Lease.LeaseGroupId != null,
            input.Lease.BillingPeriod);
    }

    private static decimal ToPeriodAmount(decimal unitValue, Lease lease)
        => unitValue * (int)lease.BillingPeriod;

    public void ValidateDecisions(LeaseRateFreezePlanDecisionsInput input)
    {
        Guard.Conflict(
            !input.Plan.IsRentFree && !input.Plan.Lines.Any(IsRentLine),
            "Kira Bedeli borç tipi aktif olmadan ücretli sözleşme onaylanamaz.",
            LeaseErrorCodes.ActiveRentChargeTypeRequired);

        var missing = input.Plan.MissingLines;
        var missingKeys = missing.Select(line => (line.LeaseAreaId, line.ChargeTypeId)).ToHashSet();
        Guard.Conflict(
            input.Decisions.Select(d => (d.LeaseAreaId, d.ChargeTypeId)).Distinct().Count() != input.Decisions.Count,
            "Aynı alan ve borç tipi için birden fazla karar verilemez.",
            LeaseErrorCodes.RateDecisionInvalid);
        Guard.Conflict(
            input.Decisions.Any(d => !missingKeys.Contains((d.LeaseAreaId, d.ChargeTypeId))),
            "Tarife önizlemesi değişti. Sayfayı yenileyip kararları yeniden verin.",
            LeaseErrorCodes.RatePreviewChanged);

        var decisionMap = input.Decisions.ToDictionary(d => (d.LeaseAreaId, d.ChargeTypeId));
        foreach (var line in missing.OrderByDescending(item => item.BlocksApproval))
        {
            if (!decisionMap.TryGetValue((line.LeaseAreaId, line.ChargeTypeId), out var decision))
            {
                Guard.Conflict(
                    line.BlocksApproval,
                    RentRateMessage,
                    LeaseErrorCodes.PositiveRentRateRequired);
                Guard.Conflict(
                    input.Decisions.Count > 0,
                    "Tarife önizlemesi değişti. Sayfayı yenileyip kararları yeniden verin.",
                    LeaseErrorCodes.RatePreviewChanged);
                Guard.Conflict(
                    true,
                    $"{line.AreaName} için {line.ChargeTypeName} tarifesi bulunamadı; özel fiyat girin ya da kesilmeyecek olarak işaretleyin.",
                    LeaseErrorCodes.RateDecisionRequired);
                continue;
            }

            if (decision.NotCharged)
            {
                Guard.Conflict(
                    line.BlocksApproval,
                    "Kira bedeli kesilmeyecek olarak işaretlenemez.",
                    LeaseErrorCodes.RentNotChargedForbidden);
                continue;
            }

            EnsureNonRentChargeAllowed(input.Plan, line);
            var area = input.Plan.Areas.Single(item => item.LeaseAreaId == line.LeaseAreaId);
            Guard.Conflict(
                decision.CalculationMethod == null || decision.UnitValue == null || decision.KdvRate == null
                    || !RateValuePolicy.IsValid(
                        decision.UnitValue.Value, decision.KdvRate.Value, decision.CalculationMethod.Value)
                    || !LeaseRatePolicy.CanUseCalculationMethod(area.RentedArea, decision.CalculationMethod.Value),
                $"{line.AreaName} için {line.ChargeTypeName} özel fiyat değerleri geçersiz.",
                LeaseErrorCodes.RateDecisionInvalid);
        }
    }

    public async Task EnsurePaymentStoresAsync(LeaseRateFreezePlanDecisionsInput input)
    {
        var mismatches = await GetPaymentStoreMismatchesAsync(input);
        Guard.Conflict(mismatches.Count > 0, string.Join(" ", mismatches), LeaseErrorCodes.StoreMismatch);
    }

    public async Task<IReadOnlyList<string>> GetPaymentStoreMismatchesAsync(LeaseRateFreezePlanDecisionsInput input)
    {
        return await GetStoreMismatchesAsync(GetEffectiveLines(input.Plan, input.Decisions)
            .Where(item => item.Source != LeaseRateSource.NotCharged)
            .Select(item => item.Line));
    }

    public Task<IReadOnlyList<string>> GetStoreMismatchesAsync(GetLeaseRateStoreMismatchesInput input)
        => GetPeriodStoreMismatchesAsync(
            input.Lease, input.EffectiveFrom, input.EndDate, input.Lines, new Dictionary<(int, int), LeaseRateFreezeDecision>());

    private async Task EnsureStoresForPeriodAsync(
        Lease lease,
        DateTime effectiveFrom,
        DateTime endDate,
        IReadOnlyList<LeaseExtensionRateLineDto> lines,
        IReadOnlyDictionary<(int LeaseAreaId, int ChargeTypeId), LeaseRateFreezeDecision> decisionMap)
    {
        var mismatches = await GetPeriodStoreMismatchesAsync(lease, effectiveFrom, endDate, lines, decisionMap);
        Guard.Conflict(mismatches.Count > 0, string.Join(" ", mismatches), LeaseErrorCodes.StoreMismatch);
    }

    // Yazılacak satırlar mevcut frozen satırlarla birleştirilir (aynı alan × tip × EffectiveFrom'daki satırın yerini alır,
    // WriteRowAsync gibi); yazım başlangıcı ve sonraki her farklı EffectiveFrom ayı için, sözleşme bitiş ayına kadar
    // (uzatmada yeni bitiş) kesilen alan kümesi denetlenir.
    private async Task<IReadOnlyList<string>> GetPeriodStoreMismatchesAsync(
        Lease lease,
        DateTime effectiveFrom,
        DateTime endDate,
        IReadOnlyList<LeaseExtensionRateLineDto> lines,
        IReadOnlyDictionary<(int LeaseAreaId, int ChargeTypeId), LeaseRateFreezeDecision> decisionMap)
    {
        var written = new List<LeaseRateRow>();
        var nextId = -1;
        foreach (var item in lines)
        {
            var line = item.Current;
            LeaseRateSource source;
            if (decisionMap.TryGetValue((line.LeaseAreaId, line.ChargeTypeId), out var decision))
                source = decision.NotCharged ? LeaseRateSource.NotCharged : LeaseRateSource.LeaseSpecific;
            else if (!line.IsMissing)
                source = line.Source!.Value;
            else
                continue;
            written.Add(new LeaseRateRow(nextId--, line.LeaseAreaId, line.ChargeTypeId, effectiveFrom, source));
        }

        var frozen = await leaseRateRepository.GetFrozenForLeaseAsync(lease.Id);
        var writtenKeys = written.Select(row => (row.LeaseAreaId, row.ChargeTypeId)).ToHashSet();
        var rows = frozen
            .Where(rate => !(rate.EffectiveFrom == effectiveFrom && writtenKeys.Contains((rate.LeaseAreaId, rate.ChargeTypeId))))
            .Select(rate => new LeaseRateRow(
                rate.Id, rate.LeaseAreaId, rate.ChargeTypeId, rate.EffectiveFrom, rate.Source))
            .Concat(written)
            .ToList();
        var schedule = ScheduleOf(lease.BillingPeriod);
        var endMonth = ContainingPeriodMonth(lease, endDate);
        var months = frozen
            .Select(rate => rate.EffectiveFrom)
            .Where(start => start > effectiveFrom)
            .Append(effectiveFrom)
            .Where(month => month <= endMonth)
            .Distinct()
            .OrderBy(month => month)
            .ToList();

        var messages = new List<string>();
        foreach (var month in months)
        {
            var charged = lines
                .Select(item => item.Current)
                .Where(line => LeaseRateSelectionPolicy.SelectForMonth(
                        rows, line.LeaseAreaId, line.ChargeTypeId, month, line.Behavior, lease.StartDate, schedule).Kind
                    == LeaseRateSelectionKind.Selected);
            messages.AddRange(await GetStoreMismatchesAsync(charged, month));
        }

        return messages.Distinct().ToList();
    }

    private async Task<IReadOnlyList<string>> GetStoreMismatchesAsync(
        IEnumerable<LeaseRateFreezeLine> chargedLines, DateTime? month = null)
    {
        var messages = new List<string>();
        if (!operationalPolicyProvider.IsOnlinePaymentEnabled())
            return messages;
        foreach (var group in chargedLines.GroupBy(line => line.ChargeTypeId))
        {
            var lines = group.ToList();
            if (lines.Count < 2) continue;

            var stores = new HashSet<int?>();
            foreach (var line in lines)
                stores.Add(await GetRoutedStoreIdAsync(line.ChargeTypeId, line.SpaceId));
            if (stores.Count <= 1) continue;

            messages.Add(
                $"Alanlar bu borç tipi için farklı ödeme mağazalarına gidiyor; ayrı sözleşme yapın. "
                + $"Borç tipi: {lines[0].ChargeTypeName}; alanlar: {string.Join(", ", lines.Select(line => line.AreaName))}"
                + (month == null ? "." : $"; dönem: {month.Value.ToString("MM.yyyy", System.Globalization.CultureInfo.InvariantCulture)}."));
        }

        return messages;
    }

    public LeaseApprovalSummary CalculateSummary(LeaseRateFreezePlanDecisionsInput input)
    {
        var effective = GetEffectiveLines(input.Plan, input.Decisions).ToList();
        var rows = effective
            .Select((item, index) => new LeaseRateRow(
                index + 1,
                item.Line.LeaseAreaId,
                item.Line.ChargeTypeId,
                input.Plan.EffectiveFrom,
                item.Source))
            .ToList();
        var details = new List<ChargeDetailInput>();
        foreach (var item in effective)
        {
            var selection = LeaseRateSelectionPolicy.SelectForMonth(
                rows,
                item.Line.LeaseAreaId,
                item.Line.ChargeTypeId,
                input.Plan.EffectiveFrom,
                item.Line.Behavior,
                input.Plan.LeaseStartDate,
                ScheduleOf(input.Plan.BillingPeriod));
            if (selection.Kind != LeaseRateSelectionKind.Selected) continue;

            var area = input.Plan.Areas.Single(a => a.LeaseAreaId == item.Line.LeaseAreaId);
            var multiplier = LeaseRatePolicy.CalculateMultiplier(
                item.Method!.Value,
                area.SpaceArea,
                area.RentedArea,
                item.Source == LeaseRateSource.LeaseSpecific,
                input.Plan.IsInLeaseGroup);
            details.Add(new ChargeDetailInput(
                item.Line.LeaseAreaId,
                item.Line.ChargeTypeId,
                null,
                item.Method.Value,
                item.UnitValue!.Value,
                multiplier,
                item.KdvRate!.Value));
        }

        var lineByType = input.Plan.Lines
            .GroupBy(line => line.ChargeTypeId)
            .ToDictionary(group => group.Key, group => group.First());
        var composed = ChargeCompositionPolicy.Compose(details);
        var monthly = composed
            .Where(line => lineByType[line.ChargeTypeId].Behavior == ChargeTypeBehavior.MonthlyFixed)
            .ToList();
        return new LeaseApprovalSummary(
            composed.Where(line => IsRentLine(lineByType[line.ChargeTypeId])).Sum(line => line.Amount),
            monthly.Any(line => line.KdvRate > 0),
            monthly.Sum(line => line.Amount),
            monthly.Sum(line => line.TotalAmount));
    }

    public async Task<IReadOnlyList<LeaseRate>> ApplyAsync(LeaseRateFreezePlanDecisionsInput input)
    {
        ValidateDecisions(input);
        var rows = await leaseRateRepository.GetAllForLeaseAsync(input.Plan.LeaseId);
        var now = clock.Now;
        var written = new List<LeaseRate>();
        foreach (var item in GetEffectiveLines(input.Plan, input.Decisions))
            written.Add(await WriteRowAsync(
                rows, input.Plan, item.Line, item.Source, item.Method, item.UnitValue, item.KdvRate, !item.Line.IsMissing, now));

        var covered = written.Select(row => (row.LeaseAreaId, row.ChargeTypeId)).ToHashSet();
        Guard.Conflict(
            input.Plan.Lines.Any(line => !covered.Contains((line.LeaseAreaId, line.ChargeTypeId))),
            "Tarife dondurma tüm alan ve borç tiplerini kapsamıyor.",
            LeaseErrorCodes.RateCoverageIncomplete);
        return written;
    }

    public async Task<LeaseApprovalPreviewDto> GetApprovalPreviewAsync(GetLeaseRateApprovalPreviewInput input)
    {
        var effectiveFrom = new DateTime(input.Lease.StartDate.Year, input.Lease.StartDate.Month, 1);
        var plan = await BuildPlanAsync(new BuildLeaseRateFreezePlanInput(input.Lease, effectiveFrom, clock.Today.Year));
        var planDecisions = new LeaseRateFreezePlanDecisionsInput(plan, Array.Empty<LeaseRateFreezeDecision>());
        var blockers = new List<string>();
        if (!plan.IsRentFree && !plan.Lines.Any(IsRentLine))
            blockers.Add("Kira Bedeli borç tipi aktif olmadan ücretli sözleşme onaylanamaz.");
        blockers.AddRange(await GetPaymentStoreMismatchesAsync(planDecisions));
        var summary = CalculateSummary(planDecisions);
        if (!plan.IsRentFree
            && plan.Lines.Any(IsRentLine)
            && !plan.Lines.Any(line => IsRentLine(line) && line.IsMissing)
            && summary.MonthlyRentAmount <= 0)
            blockers.Add(RentRateMessage);

        return new LeaseApprovalPreviewDto(
            input.Lease.Id, input.Lease.TenantId, plan, blockers, summary.MonthlyRentAmount, summary.IsKdvApplied,
            summary.MonthlyTotalAmount, summary.MonthlyTotalWithKdv, input.Lease.BillingPeriod);
    }

    public async Task<LeaseExtensionPreviewDto> GetExtensionPreviewAsync(GetLeaseRateExtensionPreviewInput input)
    {
        var (effectiveFrom, oldMonth) = ExtensionMonths(input.Lease);
        var (plan, lines) = await BuildRatesAsync(input.Lease, effectiveFrom, oldMonth);
        return new LeaseExtensionPreviewDto(
            input.Lease.Id, input.Lease.EndDate, input.NewEndDate, plan.EffectiveFrom, plan.FreezeYear, lines,
            await GetStoreMismatchesAsync(
                new GetLeaseRateStoreMismatchesInput(input.Lease, plan.EffectiveFrom, input.NewEndDate, lines)));
    }

    public Task<IReadOnlyList<LeaseRate>> ApplyExtensionAsync(ApplyLeaseRateExtensionInput input)
    {
        var (effectiveFrom, oldMonth) = ExtensionMonths(input.Lease);
        return ApplyRatesAsync(input.Lease, effectiveFrom, oldMonth, input.NewEndDate, input.Decisions, input.CanOverrideRate);
    }

    public async Task<IReadOnlyList<LeaseExtensionRateLineDto>> GetRegenerationRatesAsync(GetLeaseRegenerationRatesInput input)
        => (await BuildRatesAsync(input.Lease, input.StartMonth, input.StartMonth)).Lines;

    public Task<IReadOnlyList<LeaseRate>> ApplyRegenerationAsync(ApplyLeaseRateRegenerationInput input)
        => ApplyRatesAsync(input.Lease, input.StartMonth, input.StartMonth, input.Lease.EndDate, input.Decisions, input.CanOverrideRate);

    private bool AnchoredMonthly => operationalPolicyProvider.Current.AnchoredMonthlyPeriods;

    private BillingSchedule ScheduleOf(BillingPeriod period)
        => BillingSchedule.From(period, AnchoredMonthly);

    private (DateTime EffectiveFrom, DateTime OldMonth) ExtensionMonths(Lease lease)
        => (LeaseRateSelectionPolicy.EffectiveMonthForExtension(
                lease.EndDate.Date.AddDays(1), ScheduleOf(lease.BillingPeriod), lease.StartDate),
            ContainingPeriodMonth(lease, lease.EndDate));

    private DateTime ContainingPeriodMonth(Lease lease, DateTime date)
    {
        var schedule = ScheduleOf(lease.BillingPeriod);
        var day = !schedule.IsCalendarMonthly
            ? BillingPeriodPolicy.GetContainingPeriodStart(lease.StartDate, schedule.Months, date)
            : date;
        return new DateTime(day.Year, day.Month, 1);
    }

    private async Task<IReadOnlyList<LeaseRate>> ApplyRatesAsync(
        Lease lease,
        DateTime effectiveFrom,
        DateTime oldMonth,
        DateTime endDate,
        IReadOnlyList<LeaseRateFreezeDecision> decisions,
        bool canOverrideRate)
    {
        var (plan, lines) = await BuildRatesAsync(lease, effectiveFrom, oldMonth);
        ValidateExtensionDecisions(plan, lines, decisions, canOverrideRate);
        var decisionMap = decisions.ToDictionary(d => (d.LeaseAreaId, d.ChargeTypeId));
        await EnsureStoresForPeriodAsync(lease, effectiveFrom, endDate, lines, decisionMap);
        var rows = await leaseRateRepository.GetAllForLeaseAsync(lease.Id);
        var now = clock.Now;
        var written = new List<LeaseRate>();
        foreach (var item in lines)
        {
            var line = item.Current;
            if (decisionMap.TryGetValue((line.LeaseAreaId, line.ChargeTypeId), out var decision))
                written.Add(await WriteRowAsync(
                    rows, plan, line,
                    decision.NotCharged ? LeaseRateSource.NotCharged : LeaseRateSource.LeaseSpecific,
                    decision.CalculationMethod, decision.UnitValue, decision.KdvRate, false, now));
            else if (!line.IsMissing)
                written.Add(await WriteRowAsync(
                    rows, plan, line, line.Source!.Value,
                    line.CalculationMethod, line.UnitValue, line.KdvRate, true, now));
        }

        return written;
    }

    private async Task<(LeaseRateFreezePlan Plan, List<LeaseExtensionRateLineDto> Lines)> BuildRatesAsync(
        Lease lease, DateTime effectiveFrom, DateTime oldMonth)
    {
        var plan = await BuildPlanAsync(new BuildLeaseRateFreezePlanInput(lease, effectiveFrom, clock.Today.Year, ReuseDraftRows: false));
        var frozen = await leaseRateRepository.GetFrozenForLeaseAsync(lease.Id);
        var rows = frozen
            .Select(rate => new LeaseRateRow(
                rate.Id, rate.LeaseAreaId, rate.ChargeTypeId, rate.EffectiveFrom, rate.Source))
            .ToList();
        var byId = frozen.ToDictionary(rate => rate.Id);
        var lines = plan.Lines
            .Select(line =>
            {
                var selection = LeaseRateSelectionPolicy.SelectForMonth(
                    rows, line.LeaseAreaId, line.ChargeTypeId, oldMonth, line.Behavior, lease.StartDate, ScheduleOf(lease.BillingPeriod));
                var old = selection.Row == null ? null : byId[selection.Row.Id];
                var area = plan.Areas.Single(item => item.LeaseAreaId == line.LeaseAreaId);
                var currentAmount = line.CalculationMethod == null || line.UnitValue == null
                    ? 0m
                    : LeaseRatePolicy.CalculateBaseAmount(
                        line.CalculationMethod.Value, line.UnitValue.Value, area.SpaceArea, area.RentedArea,
                        line.Source == LeaseRateSource.LeaseSpecific,
                        plan.IsInLeaseGroup);
                return new LeaseExtensionRateLineDto(
                    line,
                    old?.Source,
                    old?.CalculationMethod,
                    old?.UnitValue,
                    old?.KdvRate,
                    rows.Any(row => row.LeaseAreaId == line.LeaseAreaId
                        && row.ChargeTypeId == line.ChargeTypeId
                        && row.EffectiveFrom == effectiveFrom),
                    line.IsMissing,
                    area.RentedArea,
                    currentAmount);
            })
            .ToList();
        return (plan, lines);
    }

    private void ValidateExtensionDecisions(
        LeaseRateFreezePlan plan,
        IReadOnlyList<LeaseExtensionRateLineDto> lines,
        IReadOnlyList<LeaseRateFreezeDecision> decisions,
        bool canOverrideRate)
    {
        Guard.Conflict(
            !plan.IsRentFree && !plan.Lines.Any(IsRentLine),
            "Kira Bedeli borç tipi aktif olmadan ücretli sözleşme için tarife yazılamaz.",
            LeaseErrorCodes.ActiveRentChargeTypeRequired);
        Guard.Conflict(
            decisions.Select(d => (d.LeaseAreaId, d.ChargeTypeId)).Distinct().Count() != decisions.Count,
            "Aynı alan ve borç tipi için birden fazla karar verilemez.",
            LeaseErrorCodes.RateDecisionInvalid);
        var byKey = lines.ToDictionary(item => (item.Current.LeaseAreaId, item.Current.ChargeTypeId));
        Guard.Conflict(
            decisions.Any(d => !byKey.ContainsKey((d.LeaseAreaId, d.ChargeTypeId))),
            "Tarife önizlemesi değişti. Sayfayı yenileyip kararları yeniden verin.",
            LeaseErrorCodes.RatePreviewChanged);

        foreach (var decision in decisions)
        {
            var line = byKey[(decision.LeaseAreaId, decision.ChargeTypeId)].Current;
            var chargedRent = !plan.IsRentFree && IsRentLine(line);
            if (decision.NotCharged)
            {
                Guard.Conflict(
                    !line.IsMissing,
                    "Tarife önizlemesi değişti. Sayfayı yenileyip kararları yeniden verin.",
                    LeaseErrorCodes.RatePreviewChanged);
                Guard.Conflict(
                    chargedRent,
                    "Kira bedeli kesilmeyecek olarak işaretlenemez.",
                    LeaseErrorCodes.RentNotChargedForbidden);
                continue;
            }

            Guard.Forbidden(
                !canOverrideRate,
                "Sözleşme tarifesini değiştirme yetkiniz bulunmuyor.",
                LeaseErrorCodes.OverrideRateForbidden);
            EnsureNonRentChargeAllowed(plan, line);
            var area = plan.Areas.Single(item => item.LeaseAreaId == line.LeaseAreaId);
            Guard.Conflict(
                decision.CalculationMethod == null || decision.UnitValue == null || decision.KdvRate == null
                    || !RateValuePolicy.IsValid(
                        decision.UnitValue.Value, decision.KdvRate.Value, decision.CalculationMethod.Value)
                    || !LeaseRatePolicy.CanUseCalculationMethod(area.RentedArea, decision.CalculationMethod.Value),
                $"{line.AreaName} için {line.ChargeTypeName} özel fiyat değerleri geçersiz.",
                LeaseErrorCodes.RateDecisionInvalid);
            Guard.Conflict(
                chargedRent && decision.UnitValue <= 0,
                RentRateMessage,
                LeaseErrorCodes.PositiveRentRateRequired);
        }

        var decided = decisions.Select(d => (d.LeaseAreaId, d.ChargeTypeId)).ToHashSet();
        foreach (var item in lines.Where(item => item.NeedsDecision)
                     .OrderByDescending(item => item.BlocksExtension))
        {
            if (decided.Contains((item.Current.LeaseAreaId, item.Current.ChargeTypeId))) continue;

            Guard.Conflict(
                item.BlocksExtension,
                RentRateMessage,
                LeaseErrorCodes.PositiveRentRateRequired);
            Guard.Conflict(
                true,
                $"{item.Current.AreaName} için {item.Current.ChargeTypeName} tarifesi bulunamadı; özel fiyat girin ya da kesilmeyecek olarak işaretleyin.",
                LeaseErrorCodes.RateDecisionRequired);
        }

        var decisionMap = decisions.ToDictionary(d => (d.LeaseAreaId, d.ChargeTypeId));
        var effectiveLines = plan.Lines
            .Select(line => decisionMap.TryGetValue((line.LeaseAreaId, line.ChargeTypeId), out var decision)
                && !decision.NotCharged
                    ? line with
                    {
                        Source = LeaseRateSource.LeaseSpecific,
                        CalculationMethod = decision.CalculationMethod,
                        UnitValue = decision.UnitValue,
                        KdvRate = decision.KdvRate,
                        IsMissing = false,
                        BlocksApproval = false
                    }
                    : line)
            .ToList();
        var summary = CalculateSummary(new LeaseRateFreezePlanDecisionsInput(plan with { Lines = effectiveLines }, []));
        Guard.Conflict(
            !plan.IsRentFree && summary.MonthlyRentAmount <= 0,
            RentRateMessage,
            LeaseErrorCodes.PositiveRentRateRequired);
    }

    private async Task<LeaseRate> WriteRowAsync(
        List<LeaseRate> rows,
        LeaseRateFreezePlan plan,
        LeaseRateFreezeLine line,
        LeaseRateSource source,
        CalculationMethod? method,
        decimal? unitValue,
        decimal? kdvRate,
        bool fromTree,
        DateTime frozenAt)
    {
        var row = rows.FirstOrDefault(rate =>
            rate.LeaseAreaId == line.LeaseAreaId
            && rate.ChargeTypeId == line.ChargeTypeId
            && rate.EffectiveFrom == plan.EffectiveFrom);
        if (row == null)
        {
            row = new LeaseRate
            {
                LeaseId = plan.LeaseId,
                LeaseAreaId = line.LeaseAreaId,
                ChargeTypeId = line.ChargeTypeId,
                EffectiveFrom = plan.EffectiveFrom
            };
            await leaseRateRepository.AddAsync(row);
            rows.Add(row);
        }

        var charged = source != LeaseRateSource.NotCharged;
        var keepSources = charged && fromTree;
        row.TenantCategoryId = plan.TenantCategoryId;
        row.Source = source;
        row.CalculationMethod = charged ? method : null;
        row.UnitValue = charged ? unitValue : null;
        row.KdvRate = charged ? kdvRate : null;
        row.SourceSpaceId = keepSources ? line.SourceSpaceId : null;
        row.SourceSpaceRateId = keepSources ? line.SourceSpaceRateId : null;
        row.SourceRateScheduleId = keepSources ? line.SourceRateScheduleId : null;
        row.FrozenAt = frozenAt;
        return row;
    }

    private IEnumerable<EffectiveLine> GetEffectiveLines(
        LeaseRateFreezePlan plan,
        IReadOnlyList<LeaseRateFreezeDecision> decisions)
    {
        var decisionMap = decisions.ToDictionary(d => (d.LeaseAreaId, d.ChargeTypeId));
        foreach (var line in plan.Lines)
        {
            if (!line.IsMissing)
            {
                yield return new EffectiveLine(line, line.Source!.Value, line.CalculationMethod, line.UnitValue, line.KdvRate);
                continue;
            }

            if (!decisionMap.TryGetValue((line.LeaseAreaId, line.ChargeTypeId), out var decision)) continue;
            yield return decision.NotCharged
                ? new EffectiveLine(line, LeaseRateSource.NotCharged, null, null, null)
                : new EffectiveLine(line, LeaseRateSource.LeaseSpecific,
                    decision.CalculationMethod, decision.UnitValue, decision.KdvRate);
        }
    }

    private async Task<int?> GetRoutedStoreIdAsync(int chargeTypeId, int spaceId)
    {
        var candidate = await paymentStoreRoutingRepository.GetResolutionCandidateAsync(chargeTypeId, spaceId);
        return candidate is { RoutingId: not null } ? candidate.StoreId : null;
    }

    private void EnsureNonRentChargeAllowed(LeaseRateFreezePlan plan, LeaseRateFreezeLine line)
        => Guard.Conflict(
            !ScheduleOf(plan.BillingPeriod).IsCalendarMonthly && !IsRentLine(line),
            "3 veya 12 aylık ya da başlangıç gününe bağlı aylık sözleşmede kira dışı borç kalemi için tahakkuk kararı verilemez; kesilmeyecek olarak işaretleyin.",
            LeaseErrorCodes.BillingPeriodNonRentChargeForbidden);

    private static bool IsRentLine(LeaseRateFreezeLine line)
        => string.Equals(line.ChargeTypeCode, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase);

    private static LeaseRateFreezeLine CreateLine(
        LeaseArea area,
        ChargeType type,
        bool isRentFree,
        LeaseRateSource? source,
        CalculationMethod? method,
        decimal? unitValue,
        decimal? kdvRate,
        int? sourceSpaceId,
        int? sourceSpaceRateId,
        int? sourceRateScheduleId)
    {
        var missing = source == null;
        return new LeaseRateFreezeLine(
            area.Id,
            area.SpaceId,
            area.SnapshotName,
            area.SnapshotPath,
            type.Id,
            type.Name,
            type.Code,
            type.Behavior,
            source,
            method,
            unitValue,
            kdvRate,
            sourceSpaceId,
            sourceSpaceRateId,
            sourceRateScheduleId,
            missing,
            missing && !isRentFree
                && string.Equals(type.Code, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase));
    }
}
