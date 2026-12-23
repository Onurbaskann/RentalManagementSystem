using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Reporting;
using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Leases;
using KiraTakip.Services.Leases;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Reporting;

public class StatisticsService(
    IChargeTypeRepository chargeTypeRepository,
    ILeaseRepository leaseRepository,
    ILeaseRateRepository leaseRateRepository,
    IRateResolverService rateResolver,
    IBatchRateResolver batchRateResolver,
    IOperationalPolicyProvider operationalPolicyProvider,
    IBusinessClock clock) : IStatisticsService
{
    public bool IsActive(GetLeaseActiveStateInput input)
        => LeaseSchedulePolicy.IsActive(input.Status, input.StartDate, input.EndDate, clock.Now);

    public Task<decimal> GetMonthlyAmountAsync(GetLeaseMonthlyAmountInput input)
        => GetMonthlyAmountAsync(input.Lease, clock.Today, clampToLeaseStart: true);

    public Task<decimal> GetMonthlyAmountAsync(GetLeaseMonthlyAmountAtMonthInput input)
        => GetMonthlyAmountAsync(input.Lease, input.Month, clampToLeaseStart: false);

    private async Task<decimal> GetMonthlyAmountAsync(LeaseAmountContextDto lease, DateTime month, bool clampToLeaseStart)
    {
        var frozen = await GetFrozenMonthlyAmountsAsync([(lease.LeaseId, lease.IsRentFree)], month, clampToLeaseStart);
        if (frozen.TryGetValue(lease.LeaseId, out var amount)) return amount;

        return await GetMonthlyAmountAsync(
            lease.LeaseId,
            lease.TenantId,
            lease.PrimaryArea?.SpaceId ?? 0,
            await GetPricingAreasAsync(lease),
            month,
            lease.IsRentFree);
    }

    private async Task<IReadOnlyList<FrozenAreaPricingInfo>> GetPricingAreasAsync(LeaseAmountContextDto lease)
    {
        var infos = await leaseRepository.GetAreaPricingInfosAsync([lease.LeaseId]);
        if (infos.Count > 0) return infos.OrderBy(info => info.LeaseAreaId).ToList();

        var primary = lease.PrimaryArea;
        return primary == null
            ? []
            : [new FrozenAreaPricingInfo(
                lease.LeaseId,
                primary.LeaseAreaId,
                primary.SpaceArea,
                primary.RentedArea,
                lease.StartDate,
                primary.SpaceId,
                lease.IsInLeaseGroup)];
    }

    private static decimal SumBaseAmount(RateSnapshot snapshot, IReadOnlyList<FrozenAreaPricingInfo> areas)
    {
        var isLeaseSpecific = snapshot.SourceType == LineItemSourceType.LeaseRateOverride;
        var monthlySum = areas.Sum(area => LeaseRatePolicy.CalculateBaseAmount(
            snapshot.CalculationMethod,
            snapshot.UnitValue,
            area.SpaceArea,
            area.RentedArea,
            isLeaseSpecific,
            area.IsInLeaseGroup));
        var periodMonths = (int)areas.Select(area => area.BillingPeriod).FirstOrDefault(BillingPeriod.Monthly);
        return isLeaseSpecific ? monthlySum : monthlySum * periodMonths;
    }

    // Dondurulmuş tarifesi olan sözleşmeler için aylık tutar (K51); taslaklar sonuçta yer almaz.
    private async Task<Dictionary<int, decimal>> GetFrozenMonthlyAmountsAsync(
        IReadOnlyCollection<(int LeaseId, bool IsRentFree)> leases,
        DateTime month,
        bool clampToLeaseStart)
    {
        var result = new Dictionary<int, decimal>();
        var monthStart = new DateTime(month.Year, month.Month, 1);
        var leaseIds = leases.Select(lease => lease.LeaseId).ToList();

        var rates = await leaseRateRepository.GetFrozenForLeasesAsync(leaseIds);
        if (rates.Count == 0) return result;

        var ratesByLease = rates.GroupBy(rate => rate.LeaseId).ToDictionary(group => group.Key, group => group.ToList());
        var infos = (await leaseRepository.GetAreaPricingInfosAsync(ratesByLease.Keys.ToList()))
            .GroupBy(info => info.LeaseId)
            .ToDictionary(group => group.Key, group => group.ToDictionary(info => info.LeaseAreaId));
        var chargeTypeIds = rates.Select(rate => rate.ChargeTypeId).Distinct().ToList();
        var chargeTypes = (await chargeTypeRepository.GetAllAsync(type => chargeTypeIds.Contains(type.Id)))
            .ToDictionary(type => type.Id);

        foreach (var (leaseId, isRentFree) in leases)
        {
            if (!ratesByLease.TryGetValue(leaseId, out var leaseRates)) continue;
            var areas = infos.GetValueOrDefault(leaseId) ?? [];
            var startDate = areas.Values.Select(info => info.LeaseStartDate).FirstOrDefault();
            var schedule = BillingSchedule.From(
                areas.Values.Select(info => info.BillingPeriod).FirstOrDefault(BillingPeriod.Monthly),
                operationalPolicyProvider.Current.AnchoredMonthlyPeriods);
            var leaseMonth = !schedule.IsCalendarMonthly ? month.Date : monthStart;
            var startMonth = new DateTime(startDate.Year, startDate.Month, 1);
            if (clampToLeaseStart && startMonth > leaseMonth) leaseMonth = !schedule.IsCalendarMonthly ? startDate.Date : startMonth;
            result[leaseId] = FrozenRateAmountPolicy.MonthlyTotal(
                leaseRates, areas, chargeTypes, leaseMonth, startDate, isRentFree, schedule);
        }

        return result;
    }

    public async Task<Dictionary<int, decimal>> GetMonthlyAmountsAsync(GetLeaseMonthlyAmountsInput input)
    {
        var leases = input.Leases;
        var result = new Dictionary<int, decimal>();
        if (leases.Count == 0) return result;

        var frozen = await GetFrozenMonthlyAmountsAsync(
            leases.Select(lease => (lease.LeaseId, lease.IsRentFree)).ToList(),
            clock.Today,
            clampToLeaseStart: true);
        foreach (var (leaseId, amount) in frozen) result[leaseId] = amount;
        leases = leases.Where(lease => !frozen.ContainsKey(lease.LeaseId)).ToList();
        if (leases.Count == 0) return result;

        var allChargeTypes = await chargeTypeRepository.GetActiveGenerationTypesAsync();
        var monthlyFixedTypes = allChargeTypes
            .Where(chargeType => chargeType.Behavior == ChargeTypeBehavior.MonthlyFixed)
            .ToList();
        var period = clock.Today;

        var requests = new List<RateResolutionRequest>();
        foreach (var lease in leases)
        {
            foreach (var chargeType in monthlyFixedTypes)
            {
                if (!LeaseBillingPolicy.ShouldIncludeChargeType(lease.IsRentFree, chargeType.Code)) continue;
                requests.Add(new RateResolutionRequest(lease.LeaseId, lease.TenantId, lease.PrimaryArea?.SpaceId ?? 0, chargeType.Id, period));
            }
        }

        var snapshots = await batchRateResolver.ResolveManyAsync(new ResolveRatesBatchInput(requests));
        var infosByLease = (await leaseRepository.GetAreaPricingInfosAsync(leases.Select(lease => lease.LeaseId).ToList()))
            .GroupBy(info => info.LeaseId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<FrozenAreaPricingInfo>)group.OrderBy(info => info.LeaseAreaId).ToList());

        foreach (var lease in leases)
        {
            decimal total = 0m;
            var areas = infosByLease.TryGetValue(lease.LeaseId, out var infos)
                ? infos
                : await GetPricingAreasAsync(lease);
            foreach (var chargeType in monthlyFixedTypes)
            {
                if (!snapshots.TryGetValue((lease.LeaseId, chargeType.Id), out var snapshot) || snapshot == null) continue;
                total += SumBaseAmount(snapshot, areas);
            }
            result[lease.LeaseId] = total;
        }

        return result;
    }

    public async Task<LeaseSummaryDto> GetLeaseSummaryAsync(GetLeaseSummaryInput input)
    {
        var frozen = await GetFrozenMonthlyAmountsAsync([(input.LeaseId, input.IsRentFree)], input.CurrentTime.Date, clampToLeaseStart: true);
        var monthlyAmount = frozen.TryGetValue(input.LeaseId, out var frozenAmount)
            ? frozenAmount
            : await GetMonthlyAmountAsync(
                input.LeaseId,
                input.TenantId,
                input.SpaceId,
                await GetSummaryAreasAsync(input),
                input.CurrentTime.Date,
                input.IsRentFree);
        var isActive = LeaseSchedulePolicy.IsActive(input.Status, input.StartDate, input.EndDate, input.CurrentTime);
        var remainingDays = LeaseSchedulePolicy.GetRemainingDays(input.EndDate, input.CurrentTime);
        var durationPercentage = LeaseSchedulePolicy.GetDurationPercentage(input.StartDate, input.EndDate, input.CurrentTime);
        var spaceStatus = LeaseOccupancyPolicy.DetermineStatus(
            isActive,
            remainingDays,
            operationalPolicyProvider.Current.LeaseExpiringSoonStatusDays);

        return new LeaseSummaryDto(
            remainingDays,
            monthlyAmount,
            AnnualFromPeriodAmount(
                monthlyAmount,
                input.BillingPeriod
                    ?? (await GetSummaryAreasAsync(input)).Select(info => info.BillingPeriod).FirstOrDefault(BillingPeriod.Monthly)),
            isActive,
            durationPercentage,
            spaceStatus);
    }

    private async Task<IReadOnlyList<FrozenAreaPricingInfo>> GetSummaryAreasAsync(GetLeaseSummaryInput input)
    {
        var infos = await leaseRepository.GetAreaPricingInfosAsync([input.LeaseId]);
        return infos.Count > 0
            ? infos.OrderBy(info => info.LeaseAreaId).ToList()
            : [new FrozenAreaPricingInfo(
                input.LeaseId, 0, input.SpaceArea, input.SpaceArea, input.StartDate, input.SpaceId, false,
                input.BillingPeriod ?? BillingPeriod.Monthly)];
    }

    private async Task<decimal> GetMonthlyAmountAsync(
        int leaseId,
        int tenantId,
        int spaceId,
        IReadOnlyList<FrozenAreaPricingInfo> areas,
        DateTime period,
        bool isRentFree)
    {
        var allChargeTypes = await chargeTypeRepository.GetActiveGenerationTypesAsync();
        var chargeTypes = allChargeTypes
            .Where(chargeType => chargeType.Behavior == ChargeTypeBehavior.MonthlyFixed
                && LeaseBillingPolicy.ShouldIncludeChargeType(isRentFree, chargeType.Code))
            .ToList();

        decimal total = 0m;
        foreach (var chargeType in chargeTypes)
        {
            var snapshot = await rateResolver.ResolveAsync(
                new ResolveRateInput(leaseId, tenantId, spaceId, chargeType.Id, period));
            if (snapshot == null) continue;

            total += SumBaseAmount(snapshot, areas);
        }

        return total;
    }

    public async Task<decimal> GetAnnualAmountAsync(GetLeaseAnnualAmountInput input)
    {
        var amount = await GetMonthlyAmountAsync(new GetLeaseMonthlyAmountInput(input.Lease));
        var period = (await GetPricingAreasAsync(input.Lease)).Select(info => info.BillingPeriod).FirstOrDefault(BillingPeriod.Monthly);
        return AnnualFromPeriodAmount(amount, period);
    }

    private static decimal AnnualFromPeriodAmount(decimal periodAmount, BillingPeriod period)
        => periodAmount * 12 / (int)period;

    public int GetRemainingDays(GetLeaseRemainingDaysInput input)
        => LeaseSchedulePolicy.GetRemainingDays(input.EndDate, clock.Now);

    public double GetDurationPercentage(GetLeaseDurationPercentageInput input)
        => LeaseSchedulePolicy.GetDurationPercentage(input.StartDate, input.EndDate, clock.Now);

    public decimal CalculateInflationAdjustedAmount(CalculateInflationAdjustedAmountInput input)
    {
        Guard.Against(
            !LeaseInputRules.IsInflationRateNotNegative(input.InflationRate),
            "TÜFE oranı negatif olamaz.",
            "Lease.InvalidInflationRate");
        Guard.Against(
            !LeaseInputRules.IsInflationRateAtMostMax(input.InflationRate),
            $"TÜFE oranı en fazla {LeaseInputRules.InflationRateMax:0.##} olabilir.",
            "Lease.InvalidInflationRate");
        Guard.Against(
            !LeaseInputRules.IsInflationRateWithinPrecision(input.InflationRate),
            $"TÜFE oranı en fazla {LeaseInputRules.InflationRateDecimals} ondalıklı olmalıdır.",
            "Lease.InvalidInflationRate");
        return RentIncreasePolicy.CalculateInflationAdjustedAmount(input.CurrentAmount, input.InflationRate);
    }

    public decimal CalculateVatAmount(CalculateVatAmountInput input)
    {
        Guard.Against(
            !RentIncreasePolicy.IsValidVatRate(input.VatRate),
            KiraTakip.Domain.Financial.VatPolicy.InvalidRateMessage,
            "Lease.InvalidVatRate");
        return RentIncreasePolicy.CalculateVatAmount(input.AmountExcludingVat, input.VatRate);
    }

    public decimal CalculateVatIncludedAmount(CalculateVatIncludedAmountInput input)
    {
        Guard.Against(
            !RentIncreasePolicy.IsValidVatRate(input.VatRate),
            KiraTakip.Domain.Financial.VatPolicy.InvalidRateMessage,
            "Lease.InvalidVatRate");
        return RentIncreasePolicy.CalculateVatIncludedAmount(input.AmountExcludingVat, input.VatRate);
    }

    public RentIncreaseCalculationResult CalculateRentIncrease(CalculateRentIncreaseInput input)
    {
        Guard.InvalidField(
            !LeaseInputRules.IsRentAmountNotNegative(input.CurrentRentAmount),
            "CurrentAmount",
            "Mevcut tutar negatif olamaz.",
            LeaseErrorCodes.RentIncreaseAmountNegative);
        Guard.InvalidField(
            !LeaseInputRules.IsRentAmountAtMostMax(input.CurrentRentAmount),
            "CurrentAmount",
            "Mevcut tutar çok büyük.",
            LeaseErrorCodes.RentIncreaseAmountTooLarge);
        if (input.InflationRate is { } inflationRate)
        {
            Guard.InvalidField(
                !LeaseInputRules.IsInflationRateNotNegative(inflationRate),
                "InflationRate",
                "TÜFE oranı negatif olamaz.",
                LeaseErrorCodes.RentIncreaseInflationRateNegative);
            Guard.InvalidField(
                !LeaseInputRules.IsInflationRateAtMostMax(inflationRate),
                "InflationRate",
                $"TÜFE oranı en fazla {LeaseInputRules.InflationRateMax:0.##} olabilir.",
                LeaseErrorCodes.RentIncreaseInflationRateTooLarge);
            Guard.InvalidField(
                !LeaseInputRules.IsInflationRateWithinPrecision(inflationRate),
                "InflationRate",
                $"TÜFE oranı en fazla {LeaseInputRules.InflationRateDecimals} ondalıklı olmalıdır.",
                LeaseErrorCodes.RentIncreaseInflationRatePrecision);
        }
        Guard.InvalidField(
            input.ApplyVat && input.VatRate is { } vatRate && !LeaseInputRules.IsValidVatRate(vatRate),
            "VatRate",
            KiraTakip.Domain.Financial.VatPolicy.InvalidRateMessage,
            LeaseErrorCodes.RentIncreaseInvalidVatRate);

        var calculation = RentIncreasePolicy.Calculate(
            input.CurrentRentAmount,
            input.InflationRate,
            input.ApplyVat,
            input.VatRate);

        return new RentIncreaseCalculationResult
        {
            CurrentRentAmount = calculation.CurrentRentAmount,
            InflationRate = calculation.InflationRate,
            InflationIncreaseAmount = calculation.InflationIncreaseAmount,
            RentAfterInflation = calculation.RentAfterInflation,
            IsVatApplied = calculation.IsVatApplied,
            VatRate = calculation.VatRate,
            VatAmount = calculation.VatAmount,
            TotalIncludingVat = calculation.TotalIncludingVat
        };
    }
}
