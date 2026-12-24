using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Data;
using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Leases;
using KiraTakip.Domain.Pricing;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Pricing;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Repositories.Interfaces.Tenants;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Leases;

namespace KiraTakip.Services.Charges;

public class ChargeGenerationService(
    IChargeRepository chargeRepository,
    IChargeTypeRepository chargeTypeRepository,
    IUnitOfWork uow,
    IRateResolverService rateResolver,
    ILeaseRepository leaseRepository,
    ILeaseRateRepository leaseRateRepository,
    ISpaceRepository spaceRepository,
    ITenantRepository tenantRepository,
    IPermissionScopeReader scopeReader,
    IBusinessClock clock,
    IChargeLineItemRepository chargeLineItemRepository,
    IOperationalPolicyProvider operationalPolicyProvider) : IChargeGenerationService, ITransactionalService
{
    public async Task GenerateForLeaseAsync(GenerateLeaseChargesInput input)
    {
        var lease = Guard.NotFound(
            await leaseRepository.GetByIdAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");
        Guard.Conflict(
            !LeaseLifecycle.CanGenerateCharges(lease.Status),
            "Yalnız aktif sözleşme için tahakkuk üretilebilir.",
            "Lease.NotActive");

        await GenerateCoreAsync(lease, input.ReplacedChargeIdsByPeriod, onlyPeriodStart: null);
    }

    private static DateTime BillingEnd(Lease lease) => lease.TerminationDate ?? lease.EndDate;

    private async Task GenerateCoreAsync(
        Lease lease,
        IReadOnlyDictionary<DateTime, int>? replacedChargeIdsByPeriod,
        DateTime? onlyPeriodStart)
    {
        var leaseWithAreas = Guard.NotFound(
            await leaseRepository.GetWithAreasAsync(lease.Id),
            $"Sözleşme {lease.Id} bulunamadı.",
            "Lease.NotFound");
        Guard.Against(
            leaseWithAreas.Areas.Count == 0,
            $"Sözleşme {lease.Id} için alan bulunamadı.",
            "Lease.SpaceNotFound");

        var context = await LoadPricingContextAsync(leaseWithAreas);

        var usedChargeNos = (await chargeRepository.GetExistingChargeNosAsync()).ToHashSet();

        var schedule = ScheduleOf(lease);
        var billingEnd = BillingEnd(lease);
        foreach (var periodStartDate in ChargePeriodPolicy.GetPeriodStarts(
            lease.StartDate,
            billingEnd,
            schedule))
        {
            if (onlyPeriodStart != null && periodStartDate != onlyPeriodStart) continue;

            var periodEnd = ChargePeriodPolicy.GetPeriodEnd(
                periodStartDate, lease.StartDate, billingEnd, schedule);

            Charge? staleCharge = null;
            var existing = (await chargeRepository.GetAllAsync(t => t.LeaseId == lease.Id
                && t.PeriodStart == periodStartDate
                && t.SourceType == ChargeSourceType.Lease
                && !t.IsReplacedByRegeneration)).FirstOrDefault();
            if (existing != null)
            {
                if (existing.Status == ChargeStatus.Cancelled || existing.PeriodEnd.Date >= periodEnd.Date) continue;
                staleCharge = existing;
            }

            var lineItems = BuildLineItems(context, lease, periodStartDate);

            if (lineItems.Count == 0) continue;
            var totalAmount = lineItems.Sum(lineItem => lineItem.TotalAmount);
            if (lease.IsRentFree && !LeaseBillingPolicy.HasChargeableAmount(totalAmount))
                continue;

            int? replacedByExtensionId = null;
            if (staleCharge != null)
            {
                var candidate = (await LockAndClassifyAsync(lease.Id, periodStartDate))
                    .First(item => item.Candidate.ChargeId == staleCharge.Id);
                if (staleCharge.Status is ChargeStatus.Paid or ChargeStatus.PartiallyPaid
                    || candidate.Class == ChargeRegenerationClass.Protected)
                {
                    await AddDifferenceChargeAsync(lease, staleCharge, periodStartDate, periodEnd, lineItems, usedChargeNos, ExtensionDifferenceDescription);
                    continue;
                }

                staleCharge.Status = ChargeStatus.Cancelled;
                staleCharge.IsReplacedByRegeneration = true;
                replacedByExtensionId = staleCharge.Id;
                await uow.SaveChangesAsync();
            }

            Guard.Against(
                !ChargeNumberPolicy.TryGenerateNextChargeNo(usedChargeNos, out var chargeNo),
                "Tahakkuk No üretilemedi.");
            usedChargeNos.Add(chargeNo);

            var charge = new Charge
            {
                ChargeNo = chargeNo,
                TenantId = lease.TenantId,
                SpaceId = null,
                LeaseId = lease.Id,
                PeriodStart = periodStartDate,
                PeriodEnd = periodEnd,
                DueDate = ChargeDueDatePolicy.Calculate(
                    periodStartDate,
                    lease.StartDate,
                    lease.PaymentGraceDays),
                ExpectedAmount = lineItems.Sum(k => k.Amount),
                KdvAmount = lineItems.Sum(k => k.KdvAmount),
                TotalAmount = totalAmount,
                PaidAmount = 0,
                Status = ChargeStatus.Pending,
                SourceType = ChargeSourceType.Lease,
                ReplacesChargeId = replacedChargeIdsByPeriod?.TryGetValue(periodStartDate, out var replacedId) == true
                    ? replacedId
                    : replacedByExtensionId,
                LineItems = lineItems
            };

            await chargeRepository.AddAsync(charge);
        }

        await uow.SaveChangesAsync();
    }

    private const string ExtensionDifferenceDescription = DifferenceChargeDescriptions.Extension;

    private sealed record ShortDetail(int ChargeTypeId, int LeaseAreaId, decimal Amount, decimal KdvAmount);

    private sealed record PricingContext(
        IReadOnlyDictionary<int, LeaseArea> Areas,
        IReadOnlyDictionary<int, decimal> SpaceAreas,
        IReadOnlyList<LeaseRateRow> RateRows,
        IReadOnlyDictionary<int, LeaseRate> RatesById,
        IReadOnlyList<RateKey> Keys,
        IReadOnlyDictionary<int, ChargeType> ChargeTypes);

    private async Task<PricingContext> LoadPricingContextAsync(Lease leaseWithAreas)
    {
        var areas = leaseWithAreas.Areas.ToDictionary(area => area.Id);
        var spaceAreas = new Dictionary<int, decimal>();
        foreach (var spaceId in areas.Values.Select(area => area.SpaceId).Distinct())
        {
            var space = Guard.NotFound(
                await spaceRepository.GetNoTrackingAsync(spaceId),
                "Alan bulunamadı.",
                "Space.NotFound");
            spaceAreas[spaceId] = space.Area;
        }

        var rates = (await leaseRateRepository.GetFrozenForLeaseAsync(leaseWithAreas.Id))
            .Where(rate => areas.ContainsKey(rate.LeaseAreaId))
            .ToList();
        var keys = rates
            .Select(rate => new RateKey(rate.LeaseAreaId, rate.ChargeTypeId))
            .Distinct()
            .OrderBy(key => key.LeaseAreaId)
            .ThenBy(key => key.ChargeTypeId)
            .ToList();
        var chargeTypeIds = keys.Select(key => key.ChargeTypeId).Distinct().ToList();
        var chargeTypes = (await chargeTypeRepository.GetAllAsync(type => chargeTypeIds.Contains(type.Id)))
            .ToDictionary(type => type.Id);

        return new PricingContext(areas, spaceAreas, ToRateRows(rates), rates.ToDictionary(rate => rate.Id), keys, chargeTypes);
    }

    private BillingSchedule ScheduleOf(Lease lease)
        => BillingSchedule.From(lease.BillingPeriod, operationalPolicyProvider.Current.AnchoredMonthlyPeriods);

    private List<ChargeLineItem> BuildLineItems(PricingContext context, Lease lease, DateTime periodStartDate)
    {
        var schedule = ScheduleOf(lease);
        var proRata = ChargeProrationPolicy.CalculatePeriodMultiplier(
            periodStartDate,
            lease.StartDate,
            BillingEnd(lease),
            schedule);
        var details = new List<ChargeDetailResult>();

        foreach (var key in context.Keys)
        {
            var behavior = context.ChargeTypes[key.ChargeTypeId].Behavior;
            var selection = LeaseRateSelectionPolicy.SelectForMonth(
                context.RateRows,
                key.LeaseAreaId,
                key.ChargeTypeId,
                periodStartDate,
                behavior,
                lease.StartDate,
                schedule);
            if (selection.Kind != LeaseRateSelectionKind.Selected) continue;

            var rate = context.RatesById[selection.Row!.Id];
            var area = context.Areas[rate.LeaseAreaId];
            var method = rate.CalculationMethod!.Value;
            var unitArea = context.SpaceAreas[area.SpaceId];
            var multiplierBase = FrozenRateAmountPolicy.Multiplier(rate, unitArea, area.RentedArea, lease.LeaseGroupId != null);
            var baseAmount = FrozenRateAmountPolicy.BaseAmount(rate, unitArea, area.RentedArea, lease.LeaseGroupId != null);
            var lineItemProRata = ChargeProrationPolicy.ResolveLineItemMultiplier(behavior, proRata);
            var calculation = ChargeAmountPolicy.Calculate(baseAmount, lineItemProRata, rate.KdvRate!.Value);

            details.Add(new ChargeDetailResult(
                rate.LeaseAreaId,
                rate.ChargeTypeId,
                rate.Id,
                method,
                rate.UnitValue.Value,
                ChargeAmountPolicy.CalculateLineItemMultiplier(multiplierBase, lineItemProRata),
                rate.KdvRate.Value,
                calculation.Amount,
                calculation.VatAmount));
        }

        return ChargeCompositionPolicy.Compose(details)
            .Select(line => CreateLineItem(line, context.ChargeTypes[line.ChargeTypeId], context.RatesById))
            .ToList();
    }

    public async Task OpenRateDifferenceAsync(OpenRateDifferenceInput input)
    {
        var lease = Guard.NotFound(
            await leaseRepository.GetWithAreasAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");
        Guard.Conflict(
            !LeaseLifecycle.CanGenerateCharges(lease.Status),
            "Yalnız aktif sözleşme için tahakkuk üretilebilir.",
            "Lease.NotActive");

        var schedule = ScheduleOf(lease);
        var fromPeriodStart = input.PeriodStart.Date;
        var existingCharges = (await chargeRepository.GetAllAsync(charge => charge.LeaseId == input.LeaseId
                && charge.PeriodStart >= fromPeriodStart
                && charge.SourceType == ChargeSourceType.Lease
                && !charge.IsReplacedByRegeneration
                && charge.Status != ChargeStatus.Cancelled))
            .OrderBy(charge => charge.PeriodStart)
            .ToList();
        if (existingCharges.Count == 0) return;

        var classes = (await LockAndClassifyAsync(input.LeaseId, fromPeriodStart))
            .ToDictionary(item => item.Candidate.ChargeId, item => item.Class);
        PricingContext? context = null;
        HashSet<string>? usedChargeNos = null;
        foreach (var existing in existingCharges)
        {
            if (existing.Status is not (ChargeStatus.Paid or ChargeStatus.PartiallyPaid)
                && (!classes.TryGetValue(existing.Id, out var chargeClass) || chargeClass != ChargeRegenerationClass.Protected))
                continue;

            context ??= await LoadPricingContextAsync(lease);
            usedChargeNos ??= (await chargeRepository.GetExistingChargeNosAsync()).ToHashSet();
            var periodStart = existing.PeriodStart.Date;
            var periodEnd = ChargePeriodPolicy.GetPeriodEnd(periodStart, lease.StartDate, lease.EndDate, schedule);
            await AddDifferenceChargeAsync(
                lease, existing, periodStart, periodEnd, BuildLineItems(context, lease, periodStart), usedChargeNos, input.Description);
        }

        await uow.SaveChangesAsync();
    }

    // Verilen tahakkukun kalemleri ile aynı döneme açılmış fark borçlarının kalemleri.
    private async Task<IReadOnlyList<ShortDetail>> LoadBilledDetailsAsync(int leaseId, DateTime periodStartDate, int chargeId)
    {
        var differenceDescriptions = DifferenceChargeDescriptions.All.ToList();
        return (await chargeRepository.GetAllAsync(
                t => t.Id == chargeId
                    || (t.LeaseId == leaseId
                        && t.SourceType == ChargeSourceType.Manual
                        && t.PeriodStart == periodStartDate
                        && t.Status != ChargeStatus.Cancelled),
                t => t.LineItems
                    .Where(item => t.Id == chargeId || differenceDescriptions.Contains(item.Description))
                    .SelectMany(item => item.Details.Select(detail =>
                        new ShortDetail(item.ChargeTypeId, detail.LeaseAreaId, detail.Amount, detail.KdvAmount)))
                    .ToList()))
            .SelectMany(list => list)
            .ToList();
    }

    private async Task AddDifferenceChargeAsync(
        Lease lease,
        Charge paidShortCharge,
        DateTime periodStartDate,
        DateTime periodEnd,
        IReadOnlyList<ChargeLineItem> fullLineItems,
        HashSet<string> usedChargeNos,
        string description)
    {
        var shortDetails = (await LoadBilledDetailsAsync(lease.Id, periodStartDate, paidShortCharge.Id))
            .GroupBy(item => (item.LeaseAreaId, item.ChargeTypeId))
            .ToDictionary(
                group => group.Key,
                group => new ShortDetail(group.Key.ChargeTypeId, group.Key.LeaseAreaId, group.Sum(item => item.Amount), group.Sum(item => item.KdvAmount)));

        var lines = new List<ChargeLineItem>();
        foreach (var fullLine in fullLineItems)
        {
            var details = new List<ChargeLineItemDetail>();
            foreach (var fullDetail in fullLine.Details)
            {
                shortDetails.TryGetValue((fullDetail.LeaseAreaId, fullLine.ChargeTypeId), out var paid);
                var amount = fullDetail.Amount - (paid?.Amount ?? 0m);
                var vatAmount = fullDetail.KdvAmount - (paid?.KdvAmount ?? 0m);
                if (amount + vatAmount <= 0) continue;

                details.Add(new ChargeLineItemDetail
                {
                    LeaseAreaId = fullDetail.LeaseAreaId,
                    CalculationMethod = CalculationMethod.Fixed,
                    UnitValue = amount,
                    Multiplier = 1m,
                    KdvRate = fullDetail.KdvRate,
                    Amount = amount,
                    KdvAmount = vatAmount
                });
            }

            if (details.Count == 0) continue;
            var lineAmount = details.Sum(detail => detail.Amount);
            var lineVat = details.Sum(detail => detail.KdvAmount);
            lines.Add(new ChargeLineItem
            {
                ChargeTypeId = fullLine.ChargeTypeId,
                Description = description,
                CalculationMethod = CalculationMethod.Fixed,
                UnitValue = lineAmount,
                Multiplier = 1m,
                Amount = lineAmount,
                KdvRate = fullLine.KdvRate,
                KdvAmount = lineVat,
                TotalAmount = lineAmount + lineVat,
                SourceType = LineItemSourceType.ManualInput,
                Details = details
            });
        }

        if (lines.Count == 0) return;
        Guard.Against(
            !ChargeNumberPolicy.TryGenerateNextChargeNo(usedChargeNos, out var chargeNo),
            "Tahakkuk No üretilemedi.");
        usedChargeNos.Add(chargeNo);

        await chargeRepository.AddAsync(new Charge
        {
            ChargeNo = chargeNo,
            TenantId = lease.TenantId,
            SpaceId = null,
            LeaseId = lease.Id,
            PeriodStart = periodStartDate,
            PeriodEnd = periodEnd,
            DueDate = ChargeDueDatePolicy.Calculate(periodStartDate, lease.StartDate, lease.PaymentGraceDays),
            ExpectedAmount = lines.Sum(item => item.Amount),
            KdvAmount = lines.Sum(item => item.KdvAmount),
            TotalAmount = lines.Sum(item => item.TotalAmount),
            PaidAmount = 0,
            Status = ChargeStatus.Pending,
            SourceType = ChargeSourceType.Manual,
            LineItems = lines
        });
    }

    private static ChargeLineItem CreateLineItem(
        ChargeLineResult line,
        ChargeType chargeType,
        IReadOnlyDictionary<int, LeaseRate> ratesById)
    {
        var sources = line.Details
            .Select(detail => ratesById[detail.LeaseRateId!.Value].Source)
            .Distinct()
            .ToList();
        var source = sources.Count == 1
            ? sources[0]
            : ratesById[line.Details[0].LeaseRateId!.Value].Source;

        return new ChargeLineItem
        {
            ChargeTypeId = line.ChargeTypeId,
            Description = chargeType.Name,
            CalculationMethod = line.CalculationMethod,
            UnitValue = line.UnitValue,
            Multiplier = line.Multiplier,
            Amount = line.Amount,
            KdvRate = line.KdvRate,
            KdvAmount = line.KdvAmount,
            TotalAmount = line.TotalAmount,
            SourceType = source switch
            {
                LeaseRateSource.LeaseSpecific => LineItemSourceType.LeaseRateOverride,
                LeaseRateSource.SpaceRate => LineItemSourceType.SpaceRate,
                _ => LineItemSourceType.RateSchedule
            },
            Details = line.Details
                .Select(detail => new ChargeLineItemDetail
                {
                    LeaseAreaId = detail.LeaseAreaId,
                    LeaseRateId = detail.LeaseRateId,
                    CalculationMethod = detail.CalculationMethod,
                    UnitValue = detail.UnitValue,
                    Multiplier = detail.Multiplier,
                    KdvRate = detail.KdvRate,
                    Amount = detail.Amount,
                    KdvAmount = detail.KdvAmount
                })
                .ToList()
        };
    }

    public async Task<RegenerationPreviewDto> GetRegenerationPreviewAsync(GetRegenerationPreviewInput input)
    {
        var (leaseId, startDate) = input;
        var lease = await LoadRegenerableLeaseAsync(leaseId);
        var startMonth = RegenerationStart(lease, startDate);
        var classified = ChargeRegenerationPolicy.ClassifyAll(
            await chargeRepository.GetRegenerationCandidatesAsync(leaseId, startMonth));
        var (rates, chargeTypes) = await LoadFrozenRatesAsync(lease);

        var rateRows = ToRateRows(rates);
        var keys = DistinctKeys(rates);
        var windows = LeaseRateSelectionPolicy.RegenerationWindows(startMonth, keys, rateRows, ScheduleOf(lease))
            .ToDictionary(window => new RateKey(window.LeaseAreaId, window.ChargeTypeId));
        var ratesById = rates.ToDictionary(rate => rate.Id);
        var areas = lease.Areas.ToDictionary(area => area.Id);

        var lines = keys.Select(key =>
        {
            var type = chargeTypes[key.ChargeTypeId];
            var selection = LeaseRateSelectionPolicy.SelectForMonth(
                rateRows, key.LeaseAreaId, key.ChargeTypeId, startMonth, type.Behavior, lease.StartDate, ScheduleOf(lease));
            var old = selection.Row == null ? null : ratesById[selection.Row.Id];
            var window = windows[key];
            var next = window.UntilExclusive == null
                ? null
                : rates.FirstOrDefault(rate =>
                    rate.LeaseAreaId == key.LeaseAreaId
                    && rate.ChargeTypeId == key.ChargeTypeId
                    && rate.EffectiveFrom == window.UntilExclusive.Value);
            return new RegenerationRateLineDto(
                key.LeaseAreaId,
                areas[key.LeaseAreaId].SpaceId,
                key.ChargeTypeId,
                type.Name,
                old?.Source,
                old?.CalculationMethod,
                old?.UnitValue,
                old?.KdvRate,
                window.From,
                window.UntilExclusive,
                window.ExistingRowIdAtFrom != null,
                NextSource: next?.Source,
                NextMethod: next?.CalculationMethod,
                NextUnitValue: next?.UnitValue,
                NextKdvRate: next?.KdvRate);
        }).ToList();

        return new RegenerationPreviewDto(
            leaseId,
            startMonth,
            classified
                .Select(item => new RegenerationMonthDto(
                    item.Candidate.ChargeId,
                    item.Candidate.ChargeNo,
                    item.Candidate.PeriodStart,
                    item.Candidate.Status,
                    item.Candidate.TotalAmount,
                    item.Class,
                    ChargePeriodPolicy.GetPeriodEnd(
                        item.Candidate.PeriodStart, lease.StartDate, lease.EndDate, ScheduleOf(lease)),
                    ScheduleOf(lease).Months))
                .ToList(),
            lines,
            ChargeRegenerationPolicy.ProtectedSignature(classified));
    }

    public async Task RegenerateAsync(RegenerateLeaseChargesInput input)
    {
        var lease = await LoadRegenerableLeaseAsync(input.LeaseId);
        var startMonth = RegenerationStart(lease, input.StartDate);
        var classified = await LockAndClassifyAsync(input.LeaseId, startMonth);
        Guard.Conflict(
            input.ProtectedSignature != ChargeRegenerationPolicy.ProtectedSignature(classified),
            "Önizlemeden sonra ödeme veya kart işlemi değişti. Önizlemeyi yenileyip tekrar deneyin.",
            LeaseErrorCodes.RegenerationPreviewChanged);

        var removable = classified.Where(item => item.Class != ChargeRegenerationClass.Protected).ToList();
        var removableIds = removable.Select(item => item.Candidate.ChargeId).ToList();
        var tracked = (await chargeRepository.GetAllAsync(charge => removableIds.Contains(charge.Id)))
            .ToDictionary(charge => charge.Id);
        var replaced = new Dictionary<DateTime, int>();
        var toDelete = new List<Charge>();
        foreach (var item in removable)
        {
            var charge = tracked[item.Candidate.ChargeId];
            if (item.Class == ChargeRegenerationClass.TrackedCancel)
            {
                charge.Status = ChargeStatus.Cancelled;
                charge.IsReplacedByRegeneration = true;
                replaced[charge.PeriodStart] = charge.Id;
            }
            else
            {
                toDelete.Add(charge);
            }
        }

        await chargeRepository.DeleteRangeAsync(toDelete);
        await uow.SaveChangesAsync();
        await GenerateForLeaseAsync(new GenerateLeaseChargesInput(input.LeaseId, replaced));
    }

    private async Task<Lease> LoadRegenerableLeaseAsync(int leaseId)
    {
        var lease = Guard.NotFound(
            await leaseRepository.GetWithAreasAsync(leaseId),
            $"Sözleşme {leaseId} bulunamadı.",
            "Lease.NotFound");
        Guard.Conflict(
            !LeaseLifecycle.CanRegenerateCharges(lease.Status),
            "Yalnız aktif sözleşmenin tahakkukları yeniden üretilebilir.",
            "Lease.NotActive");
        return lease;
    }

    private async Task<IReadOnlyList<ClassifiedRegenerationCandidate>> LockAndClassifyAsync(int leaseId, DateTime firstDay)
    {
        var first = await chargeRepository.GetRegenerationCandidatesAsync(leaseId, firstDay);
        foreach (var lineItemId in first.SelectMany(candidate => candidate.LineItemIds).Distinct().Order())
            await chargeLineItemRepository.AcquirePaymentLockAsync(lineItemId);

        return ChargeRegenerationPolicy.ClassifyAll(
            await chargeRepository.GetRegenerationCandidatesAsync(leaseId, firstDay));
    }

    private async Task<(List<LeaseRate> Rates, Dictionary<int, ChargeType> ChargeTypes)> LoadFrozenRatesAsync(Lease lease)
    {
        var areaIds = lease.Areas.Select(area => area.Id).ToHashSet();
        var rates = (await leaseRateRepository.GetFrozenForLeaseAsync(lease.Id))
            .Where(rate => areaIds.Contains(rate.LeaseAreaId))
            .ToList();
        var typeIds = rates.Select(rate => rate.ChargeTypeId).Distinct().ToList();
        var chargeTypes = (await chargeTypeRepository.GetAllAsync(type => typeIds.Contains(type.Id)))
            .ToDictionary(type => type.Id);
        return (rates, chargeTypes);
    }

    private static List<LeaseRateRow> ToRateRows(IEnumerable<LeaseRate> rates)
        => rates
            .Select(rate => new LeaseRateRow(rate.Id, rate.LeaseAreaId, rate.ChargeTypeId, rate.EffectiveFrom, rate.Source))
            .ToList();

    private static List<RateKey> DistinctKeys(IEnumerable<LeaseRate> rates)
        => rates
            .Select(rate => new RateKey(rate.LeaseAreaId, rate.ChargeTypeId))
            .Distinct()
            .OrderBy(key => key.LeaseAreaId)
            .ThenBy(key => key.ChargeTypeId)
            .ToList();

    private static DateTime MonthStart(DateTime date) => new(date.Year, date.Month, 1);

    private DateTime RegenerationStart(Lease lease, DateTime date)
    {
        var schedule = ScheduleOf(lease);
        if (schedule.IsCalendarMonthly) return MonthStart(date);

        Guard.InvalidField(
            date.Date < lease.StartDate.Date
                || date.Date != BillingPeriodPolicy.GetContainingPeriodStart(lease.StartDate, schedule.Months, date),
            "StartDate",
            "Yeniden üretim tarihi bir fatura döneminin ilk günü olmalıdır.",
            LeaseErrorCodes.RegenerationStartNotPeriodStart);
        return date.Date;
    }

    public async Task RecalculatePendingDueDatesAsync(RecalculateLeaseDueDatesInput input)
    {
        var lease = Guard.NotFound(
            await leaseRepository.GetByIdAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");

        var targetStatuses = new[] { ChargeStatus.Pending, ChargeStatus.PartiallyPaid, ChargeStatus.Overdue };
        var pendingCharges = await chargeRepository.GetAllAsync(t =>
            t.LeaseId == input.LeaseId
            && t.SourceType == ChargeSourceType.Lease
            && targetStatuses.Contains(t.Status));

        if (pendingCharges.Count == 0) return;

        var today = clock.Today;
        foreach (var t in pendingCharges)
        {
            t.DueDate = ChargeDueDatePolicy.Calculate(
                t.PeriodStart,
                lease.StartDate,
                lease.PaymentGraceDays);

            t.Status = ChargeStatusPolicy.DetermineStatus(
                t.PaidAmount,
                t.TotalAmount,
                t.DueDate,
                today);
        }

        await uow.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<RetainedChargeDto>> CancelFutureChargesAsync(CancelFutureLeaseChargesInput input)
    {
        var lease = Guard.NotFound(
            await leaseRepository.GetByIdAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");

        var schedule = ScheduleOf(lease);
        var firstDay = schedule.IsCalendarMonthly
            ? MonthStart(input.TerminationDate)
            : BillingPeriodPolicy.GetContainingPeriodStart(
                lease.StartDate,
                schedule.Months,
                input.TerminationDate.Date < lease.StartDate.Date ? lease.StartDate : input.TerminationDate);
        var classified = await LockAndClassifyAsync(input.LeaseId, firstDay);
        var following = classified.Where(item => item.Candidate.PeriodStart > firstDay).ToList();
        var retained = following.Where(item => item.Class == ChargeRegenerationClass.Protected).ToList();
        var cancelIds = following
            .Where(item => item.Class != ChargeRegenerationClass.Protected)
            .Select(item => item.Candidate.ChargeId)
            .ToList();
        if (cancelIds.Count > 0)
        {
            foreach (var charge in await chargeRepository.GetAllAsync(t => cancelIds.Contains(t.Id)))
                charge.Status = ChargeStatus.Cancelled;
            await uow.SaveChangesAsync();
        }

        var terminationPeriod = classified.FirstOrDefault(item => item.Candidate.PeriodStart == firstDay);
        if (terminationPeriod != null && await ProrateTerminationPeriodAsync(lease, terminationPeriod))
            retained.Insert(0, terminationPeriod);

        return retained
            .Select(item => new RetainedChargeDto(
                item.Candidate.ChargeId,
                item.Candidate.ChargeNo,
                item.Candidate.PeriodStart,
                item.Candidate.Status,
                item.Candidate.TotalAmount))
            .ToList();
    }

    // Fesih dönemi tahakkukunu kıstlı olarak yeniden keser; dokunulamadığı için aynen kalıyorsa true döner.
    private async Task<bool> ProrateTerminationPeriodAsync(Lease lease, ClassifiedRegenerationCandidate item)
    {
        var chargeId = item.Candidate.ChargeId;
        var charge = (await chargeRepository.GetAllAsync(t => t.Id == chargeId)).Single();
        if (charge.Status == ChargeStatus.Cancelled || charge.PeriodEnd.Date <= BillingEnd(lease).Date)
            return false;

        if (charge.Status is ChargeStatus.Paid or ChargeStatus.PartiallyPaid
            || item.Class == ChargeRegenerationClass.Protected
            || (await LoadBilledDetailsAsync(lease.Id, charge.PeriodStart, chargeId: 0)).Count > 0)
            return true;

        charge.Status = ChargeStatus.Cancelled;
        charge.IsReplacedByRegeneration = true;
        await uow.SaveChangesAsync();
        await GenerateCoreAsync(
            lease,
            new Dictionary<DateTime, int> { [charge.PeriodStart] = charge.Id },
            charge.PeriodStart);
        return false;
    }

    // K: dış giriş (LeaseService.GetDefaultLineItemsAsync).
    public async Task<IList<ChargeLineItemPreview>> ComposeLineItemsAsync(ComposeLeaseLineItemsInput input)
    {
        var space = Guard.NotFound(
            await spaceRepository.GetNoTrackingAsync(input.SpaceId),
            "Alan bulunamadı.",
            "Space.NotFound");
        Guard.Forbidden(
            !scopeReader.IsSpaceInScope(space.Path),
            "Bu alan yetki kapsamınızın dışındadır.",
            "Lease.SpaceOutOfScope");
        // Kapsam dışı kiracı, var olmayan kiracıyla aynı yanıtı alır (varlık sızmasın).
        if (!await tenantRepository.IsInScopeAsync(input.TenantId, scopeReader.SpaceScope))
            throw new BusinessException("Kiracı bulunamadı.", ErrorType.NotFound, "Tenant.NotFound");
        // K32: sözleşmeye özel tarife yalnız sözleşmenin tüm alanları kapsamdaysa görünür; kapsam dışı ve olmayan sözleşme aynı yanıtı alır.
        if (input.LeaseId.HasValue
            && (await leaseRepository.GetSpacePathsByLeaseAsync(input.LeaseId.Value, scopeReader.SpaceScope)).Count == 0)
            throw new BusinessException(
                $"Sözleşme {input.LeaseId.Value} bulunamadı.", ErrorType.NotFound, "Lease.NotFound");

        return await ComposeLineItemsCoreAsync(input);
    }

    // I: çağıran alanı/sözleşmeyi yetkilendirmiştir; kapsam okunmaz. Sözleşme bilgisi filtresiz iç sorgudan gelir.
    public async Task<IList<ChargeLineItemPreview>> ComposeLineItemsCoreAsync(ComposeLeaseLineItemsInput input)
    {
        Guard.InvalidField(
            !Enum.IsDefined(input.BillingPeriod),
            "BillingPeriod",
            "Geçerli bir faturalama dönemi seçilmelidir.",
            LeaseErrorCodes.InvalidBillingPeriod);

        var space = Guard.NotFound(
            await spaceRepository.GetNoTrackingAsync(input.SpaceId),
            "Alan bulunamadı.",
            "Space.NotFound");

        Guard.NotFound(
            await tenantRepository.GetByIdAsync(input.TenantId),
            "Kiracı bulunamadı.",
            "Tenant.NotFound");

        if (input.LeaseId.HasValue)
        {
            var lease = Guard.NotFound(
                await leaseRepository.GetPricingIdentityAsync(input.LeaseId.Value),
                $"Sözleşme {input.LeaseId.Value} bulunamadı.",
                "Lease.NotFound");
            Guard.Against(
                lease.SpaceId != input.SpaceId || lease.TenantId != input.TenantId,
                "Sözleşme, alan ve kiracı bilgileri birbiriyle uyuşmuyor.",
                "Lease.PricingContextMismatch");
        }

        var leaseArea = input.LeaseId.HasValue
            ? (await leaseRepository.GetAreaPricingInfosAsync([input.LeaseId.Value]))
                .FirstOrDefault(info => info.SpaceId == input.SpaceId)
            : null;
        var rentedArea = leaseArea?.RentedArea;
        var isInLeaseGroup = leaseArea?.IsInLeaseGroup ?? false;

        var activeChargeTypes = await chargeTypeRepository.GetActiveGenerationTypesAsync();
        var previewList = new List<ChargeLineItemPreview>();
        var isRentFree = input.LeaseId.HasValue
            && await leaseRepository.GetByIdAsync<bool>(
                input.LeaseId.Value,
                lease => lease.IsRentFree);
        var storedBillingPeriod = input.LeaseId.HasValue
            ? await leaseRepository.GetByIdAsync<BillingPeriod>(input.LeaseId.Value, lease => lease.BillingPeriod)
            : input.BillingPeriod;

        foreach (var ct in activeChargeTypes)
        {
            if (!LeaseBillingPolicy.ShouldIncludeChargeType(isRentFree, ct.Code))
                continue;

            if (ct.Behavior == ChargeTypeBehavior.FirstMonthOneTime)
            {
                DateTime? start = null;
                if (input.LeaseId.HasValue)
                {
                    start = await leaseRepository.GetByIdAsync<DateTime?>(input.LeaseId.Value, s => s.StartDate);
                }
                else
                {
                    start = input.Period;
                }

                if (start.HasValue && (input.Period.Year != start.Value.Year || input.Period.Month != start.Value.Month))
                    continue;
            }

            RateSnapshot? snapshot = await rateResolver.ResolveAsync(
                new ResolveRateInput(input.LeaseId, input.TenantId, input.SpaceId, ct.Id, input.Period));

            if (snapshot != null)
            {
                // Sözleşmeye yazılmış tarife kayıtlı dönemin tutarıdır, istenen döneme çevrilir; alan/genel tarife aylıktır.
                var unitValue = snapshot.SourceType == LineItemSourceType.LeaseRateOverride
                    ? BillingPeriodPolicy.ConvertPeriodUnitValue(
                        snapshot.UnitValue, ct.Behavior, storedBillingPeriod, input.BillingPeriod)
                    : BillingPeriodPolicy.ToPeriodUnitValue(snapshot.UnitValue, ct.Behavior, input.BillingPeriod);
                var multiplierBase = LeaseRatePolicy.CalculateMultiplier(
                    snapshot.CalculationMethod,
                    space.Area,
                    rentedArea,
                    snapshot.SourceType == LineItemSourceType.LeaseRateOverride,
                    isInLeaseGroup);
                var calculation = ChargeAmountPolicy.Calculate(
                    unitValue,
                    multiplierBase,
                    snapshot.KdvRate);

                previewList.Add(new ChargeLineItemPreview
                {
                    ChargeTypeId = ct.Id,
                    ChargeTypeName = ct.Name,
                    ChargeTypeCode = ct.Code,
                    Behavior = ct.Behavior,
                    CalculationMethod = snapshot.CalculationMethod,
                    UnitValue = unitValue,
                    Multiplier = multiplierBase,
                    Amount = calculation.Amount,
                    KdvRate = snapshot.KdvRate,
                    KdvAmount = calculation.VatAmount,
                    TotalAmount = calculation.TotalAmount,
                    SourceType = snapshot.SourceType,
                    IsRateFound = true,
                    Description = ct.Name
                });
            }
            else
            {
                previewList.Add(new ChargeLineItemPreview
                {
                    ChargeTypeId = ct.Id,
                    ChargeTypeName = ct.Name,
                    ChargeTypeCode = ct.Code,
                    Behavior = ct.Behavior,
                    CalculationMethod = CalculationMethod.Fixed,
                    UnitValue = 0m,
                    Multiplier = 0m,
                    Amount = 0m,
                    KdvRate = 0m,
                    KdvAmount = 0m,
                    TotalAmount = 0m,
                    SourceType = LineItemSourceType.UndefinedRate,
                    IsRateFound = false,
                    Description = $"{ct.Name} (Fiyat Tanımsız)"
                });
            }
        }

        return previewList;
    }
}
