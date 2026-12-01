using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Reporting;
using KiraTakip.Domain.Leases;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Reporting;

public class StatisticsService(
    IChargeTypeRepository chargeTypeRepository,
    ILeaseRepository leaseRepository,
    IRateResolverService rateResolver,
    IBatchRateResolver batchRateResolver,
    IOperationalPolicyProvider operationalPolicyProvider,
    IBusinessClock clock) : IStatisticsService
{
    private static LeaseArea? GetPrimaryArea(Lease lease)
        => lease.Areas.OrderBy(area => area.Id).FirstOrDefault();

    public bool IsActive(Lease lease)
        => LeaseSchedulePolicy.IsActive(lease.Status, lease.StartDate, lease.EndDate, clock.Now);

    public async Task<decimal> GetMonthlyAmountAsync(Lease lease)
        => await GetMonthlyAmountAsync(
            lease.Id,
            lease.TenantId,
            GetPrimaryArea(lease)?.SpaceId ?? 0,
            GetPrimaryArea(lease)?.Space?.Area ?? 0m,
            clock.Today,
            lease.IsRentFree);

    public async Task<Dictionary<int, decimal>> GetMonthlyAmountsAsync(IReadOnlyCollection<Lease> leases)
    {
        var result = new Dictionary<int, decimal>();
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
                requests.Add(new RateResolutionRequest(lease.Id, lease.TenantId, GetPrimaryArea(lease)?.SpaceId ?? 0, chargeType.Id, period));
            }
        }

        var snapshots = await batchRateResolver.ResolveManyAsync(requests);
        var rentedAreas = await leaseRepository.GetRentedAreasAsync(leases.Select(lease => lease.Id).ToList());

        foreach (var lease in leases)
        {
            decimal total = 0m;
            var area = GetPrimaryArea(lease)?.Space?.Area ?? 0m;
            decimal? rentedArea = rentedAreas.TryGetValue(lease.Id, out var rented) ? rented : null;
            foreach (var chargeType in monthlyFixedTypes)
            {
                if (!snapshots.TryGetValue((lease.Id, chargeType.Id), out var snapshot) || snapshot == null) continue;
                total += LeaseRatePolicy.CalculateBaseAmount(
                    snapshot.CalculationMethod,
                    snapshot.UnitValue,
                    area,
                    rentedArea,
                    snapshot.SourceType == LineItemSourceType.LeaseRateOverride);
            }
            result[lease.Id] = total;
        }

        return result;
    }

    public async Task<LeaseSummaryDto> GetLeaseSummaryAsync(GetLeaseSummaryInput input)
    {
        var monthlyAmount = await GetMonthlyAmountAsync(
            input.LeaseId,
            input.TenantId,
            input.SpaceId,
            input.SpaceArea,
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
            monthlyAmount * 12,
            isActive,
            durationPercentage,
            spaceStatus);
    }

    private async Task<decimal> GetMonthlyAmountAsync(
        int leaseId,
        int tenantId,
        int spaceId,
        decimal area,
        DateTime period,
        bool isRentFree)
    {
        var allChargeTypes = await chargeTypeRepository.GetActiveGenerationTypesAsync();
        var chargeTypes = allChargeTypes
            .Where(chargeType => chargeType.Behavior == ChargeTypeBehavior.MonthlyFixed
                && LeaseBillingPolicy.ShouldIncludeChargeType(isRentFree, chargeType.Code))
            .ToList();

        var rentedArea = await leaseRepository.GetRentedAreaAsync(leaseId);
        decimal total = 0m;
        foreach (var chargeType in chargeTypes)
        {
            var snapshot = await rateResolver.ResolveAsync(
                leaseId,
                tenantId,
                spaceId,
                chargeType.Id,
                period);
            if (snapshot == null) continue;

            total += LeaseRatePolicy.CalculateBaseAmount(
                snapshot.CalculationMethod,
                snapshot.UnitValue,
                area,
                rentedArea,
                snapshot.SourceType == LineItemSourceType.LeaseRateOverride);
        }

        return total;
    }

    public async Task<decimal> GetAnnualAmountAsync(Lease lease)
        => await GetMonthlyAmountAsync(lease) * 12;

    public int GetRemainingDays(Lease lease)
        => LeaseSchedulePolicy.GetRemainingDays(lease.EndDate, clock.Now);

    public double GetDurationPercentage(Lease lease)
        => LeaseSchedulePolicy.GetDurationPercentage(lease.StartDate, lease.EndDate, clock.Now);

    public decimal CalculateInflationAdjustedAmount(CalculateInflationAdjustedAmountInput input)
    {
        Guard.Against(
            input.InflationRate < 0,
            "TÜFE oranı negatif olamaz.",
            "Lease.InvalidInflationRate");
        return RentIncreasePolicy.CalculateInflationAdjustedAmount(input.CurrentAmount, input.InflationRate);
    }

    public decimal CalculateVatAmount(CalculateVatAmountInput input)
    {
        Guard.Against(
            !RentIncreasePolicy.IsValidVatRate(input.VatRate),
            "KDV oranı 0-100 arasında olmalıdır.",
            "Lease.InvalidVatRate");
        return RentIncreasePolicy.CalculateVatAmount(input.AmountExcludingVat, input.VatRate);
    }

    public decimal CalculateVatIncludedAmount(CalculateVatIncludedAmountInput input)
    {
        Guard.Against(
            !RentIncreasePolicy.IsValidVatRate(input.VatRate),
            "KDV oranı 0-100 arasında olmalıdır.",
            "Lease.InvalidVatRate");
        return RentIncreasePolicy.CalculateVatIncludedAmount(input.AmountExcludingVat, input.VatRate);
    }

    public RentIncreaseCalculationResult CalculateRentIncrease(CalculateRentIncreaseInput input)
    {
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
