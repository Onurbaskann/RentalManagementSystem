using System.Globalization;
using KiraTakip.Data;
using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Leases;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Constants;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Pricing;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Leases;

public class LeaseTufeIncreaseService(
    ILeaseRepository leaseRepository,
    ILeaseRateRepository leaseRateRepository,
    IChargeTypeRepository chargeTypeRepository,
    IReferenceRateService referenceRateService,
    IChargeGenerationService chargeGenerationService,
    ILeaseApplicationRules rules,
    IPermissionScopeReader scopeReader,
    IBusinessClock clock,
    IUnitOfWork uow,
    IOperationalPolicyProvider operationalPolicyProvider) : ILeaseTufeIncreaseService, ITransactionalService
{
    private const string DifferenceDescription = DifferenceChargeDescriptions.TufeIncrease;
    private static readonly CultureInfo TurkishCulture = new("tr-TR");

    private sealed record IncreasePlan(
        DateTime Anniversary,
        DateTime EffectiveFrom,
        DateTime RegenerationStart,
        int ReferenceYear,
        int ReferenceMonth,
        string ReferenceLabel,
        decimal? Rate,
        IReadOnlyList<PlannedLine> Lines)
    {
        public IReadOnlyList<PlannedLine> LinesToIncrease => Lines.Where(line => !IsKept(line)).ToList();
        public bool RateRowExists => Lines.Count > 0 && Lines.All(IsKept);
        public bool IsKept(PlannedLine line) => line.Previous.EffectiveFrom == EffectiveFrom;
    }

    private sealed record PlannedLine(LeaseRate Previous, string ChargeTypeName, string SpacePath);

    public async Task<IReadOnlyList<PendingTufeIncreaseDto>> GetPendingAsync()
        => await leaseRepository.GetPendingTufeIncreasesAsync(
            clock.Today, scopeReader.SpaceScope, operationalPolicyProvider.Current.AnchoredMonthlyPeriods);

    public Task<int> GetPendingCountAsync()
        => leaseRepository.CountPendingTufeIncreasesAsync(
            clock.Today, scopeReader.SpaceScope, operationalPolicyProvider.Current.AnchoredMonthlyPeriods);

    public async Task<LeaseTufeIncreasePreviewDto?> GetPreviewAsync(GetLeaseTufeIncreaseInput input)
    {
        var lease = Guard.NotFound(
            await leaseRepository.GetWithActivityLogAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");
        EnsureInScope(lease);

        var plan = await PlanAsync(lease);
        if (plan == null) return null;

        var preview = await chargeGenerationService.GetRegenerationPreviewAsync(
            new GetRegenerationPreviewInput(lease.Id, plan.RegenerationStart));
        return new LeaseTufeIncreasePreviewDto(
            lease.Id,
            plan.Anniversary,
            plan.EffectiveFrom,
            plan.RegenerationStart,
            plan.ReferenceYear,
            plan.ReferenceMonth,
            plan.ReferenceLabel,
            plan.Rate,
            plan.Rate == null ? $"{plan.ReferenceLabel} oranı girilmemiş" : null,
            plan.Lines
                .Select(line => new LeaseTufeIncreaseLineDto(
                    line.Previous.LeaseAreaId,
                    line.Previous.ChargeTypeId,
                    line.ChargeTypeName,
                    line.SpacePath,
                    line.Previous.UnitValue!.Value,
                    plan.Rate == null || plan.IsKept(line) ? null : TufeIncreasePolicy.Apply(line.Previous.UnitValue.Value, plan.Rate.Value),
                    line.Previous.KdvRate!.Value,
                    plan.IsKept(line)))
                .ToList(),
            preview.Months,
            preview.ProtectedSignature,
            plan.RateRowExists);
    }

    public async Task ApplyAsync(ApplyLeaseTufeIncreaseInput input)
    {
        await rules.AcquireRootLocksAsync(
            await leaseRepository.GetSpacePathsByLeaseAsync(input.LeaseId, scopeReader.SpaceScope));
        var lease = Guard.NotFound(
            await leaseRepository.GetWithActivityLogAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");
        EnsureInScope(lease);

        var plan = await PlanAsync(lease);
        Guard.Conflict(
            plan == null || plan.Anniversary != input.AnniversaryDate.Date,
            "Bu sözleşme için bekleyen TÜFE artışı yok.",
            LeaseErrorCodes.TufeIncreaseNotPending);
        plan = plan!;
        Guard.Conflict(
            input.ProtectedSignature == null,
            "Önizleme bilgisi eksik. Önizlemeyi yenileyip tekrar deneyin.",
            LeaseErrorCodes.RegenerationPreviewChanged);
        Guard.Conflict(
            plan.Rate == null,
            $"{plan.ReferenceLabel} oranı girilmemiş",
            LeaseErrorCodes.TufeRateMissing);
        Guard.Conflict(
            plan.Lines.Count == 0,
            "TÜFE artışı uygulanacak kira bedeli satırı yok.",
            LeaseErrorCodes.TufeIncreaseNoLines);
        Guard.Conflict(
            plan.RateRowExists,
            "Artışın başlayacağı tarih için tarife satırı zaten var. Bu yılın artışını atlayabilirsiniz.",
            LeaseErrorCodes.TufeIncreaseRateRowExists);

        var rate = plan.Rate!.Value;
        var increased = plan.LinesToIncrease;
        var newRows = increased
            .Select(line => new LeaseRate
            {
                LeaseId = lease.Id,
                LeaseAreaId = line.Previous.LeaseAreaId,
                ChargeTypeId = line.Previous.ChargeTypeId,
                EffectiveFrom = plan.EffectiveFrom,
                TenantCategoryId = line.Previous.TenantCategoryId,
                Source = LeaseRateSource.LeaseSpecific,
                FrozenAt = clock.Now,
                CalculationMethod = line.Previous.CalculationMethod,
                UnitValue = TufeIncreasePolicy.Apply(line.Previous.UnitValue!.Value, rate),
                KdvRate = line.Previous.KdvRate
            })
            .ToList();
        foreach (var row in newRows)
            await leaseRateRepository.AddAsync(row);
        await uow.SaveChangesAsync();

        await chargeGenerationService.RegenerateAsync(
            new RegenerateLeaseChargesInput(lease.Id, plan.RegenerationStart, input.ProtectedSignature));
        await chargeGenerationService.OpenRateDifferenceAsync(
            new OpenRateDifferenceInput(lease.Id, plan.RegenerationStart, DifferenceDescription));

        var single = increased.Count == 1;
        lease.ActivityLog.Add(new LeaseActivityLog
        {
            LeaseId = lease.Id,
            ActivityType = LeaseActivityType.TufeIncrease,
            TransactionDate = clock.Now,
            Description = string.Create(
                TurkishCulture,
                $"TÜFE artışı uygulandı: {plan.ReferenceLabel} oranı %{rate:0.####}, yıldönümü {plan.Anniversary:dd.MM.yyyy}, geçerlilik {plan.RegenerationStart:dd.MM.yyyy}, {increased.Count} kalem{(increased.Count < plan.Lines.Count ? $", {plan.Lines.Count - increased.Count} kalemin tanımlı bedeli korundu" : "")}."),
            OldRentAmount = single ? increased[0].Previous.UnitValue : null,
            NewRentAmount = single ? newRows[0].UnitValue : null,
            InflationRate = rate,
            KdvRate = single ? increased[0].Previous.KdvRate : null
        });
        await uow.SaveChangesAsync();
    }

    public async Task SkipAsync(SkipLeaseTufeIncreaseInput input)
    {
        await rules.AcquireRootLocksAsync(
            await leaseRepository.GetSpacePathsByLeaseAsync(input.LeaseId, scopeReader.SpaceScope));
        var lease = Guard.NotFound(
            await leaseRepository.GetWithActivityLogAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");
        EnsureInScope(lease);

        var plan = await PlanAsync(lease);
        Guard.Conflict(
            plan == null || plan.Anniversary != input.AnniversaryDate.Date,
            "Bu sözleşme için bekleyen TÜFE artışı yok.",
            LeaseErrorCodes.TufeIncreaseNotPending);
        Guard.Conflict(
            !plan!.RateRowExists,
            "Artışın başlayacağı tarihte kira bedeli tüm alanlarda tanımlı olmadığından bu yılın artışı atlanamaz.",
            LeaseErrorCodes.TufeIncreaseSkipNotAllowed);

        lease.ActivityLog.Add(new LeaseActivityLog
        {
            LeaseId = lease.Id,
            ActivityType = LeaseActivityType.TufeIncrease,
            TransactionDate = clock.Now,
            Description = string.Create(
                TurkishCulture,
                $"TÜFE artışı bu yıl atlandı: yıldönümü {plan.Anniversary:dd.MM.yyyy}; {plan.EffectiveFrom:dd.MM.yyyy} tarihli tarife satırı korundu.")
        });
        await uow.SaveChangesAsync();
    }

    private async Task<IncreasePlan?> PlanAsync(Lease lease)
    {
        if (!lease.IsTufeIncreaseEnabled || !LeaseLifecycle.CanRegenerateCharges(lease.Status)) return null;

        var applied = lease.ActivityLog.Count(log => log.ActivityType == LeaseActivityType.TufeIncrease);
        var schedule = BillingSchedule.From(lease.BillingPeriod, operationalPolicyProvider.Current.AnchoredMonthlyPeriods);
        if (!TufeIncreasePolicy.IsPending(lease.StartDate, lease.EndDate, applied, clock.Today, schedule)) return null;

        var anniversary = TufeIncreasePolicy.NextAnniversary(lease.StartDate, applied);
        var effectiveFrom = TufeIncreasePolicy.EffectiveFrom(anniversary, lease.StartDate, schedule);
        var regenerationStart = TufeIncreasePolicy.RegenerationStart(anniversary, lease.StartDate, schedule);

        var (year, month) = TufeIncreasePolicy.ReferenceMonth(anniversary);
        var label = new DateTime(year, month, 1).ToString("MMMM yyyy", TurkishCulture);
        var rate = await referenceRateService.GetTufeRateAsync(new GetTufeRateInput(year, month));

        var areas = lease.Areas.ToDictionary(area => area.Id);
        var rates = (await leaseRateRepository.GetFrozenForLeaseAsync(lease.Id))
            .Where(item => areas.ContainsKey(item.LeaseAreaId))
            .ToList();
        var rows = rates
            .Select(item => new LeaseRateRow(item.Id, item.LeaseAreaId, item.ChargeTypeId, item.EffectiveFrom, item.Source))
            .ToList();
        var typeIds = rates.Select(item => item.ChargeTypeId).Distinct().ToList();
        var chargeTypes = (await chargeTypeRepository.GetAllAsync(type => typeIds.Contains(type.Id)))
            .ToDictionary(type => type.Id);
        var ratesById = rates.ToDictionary(item => item.Id);

        var lines = new List<PlannedLine>();
        foreach (var key in rates
            .Select(item => new RateKey(item.LeaseAreaId, item.ChargeTypeId))
            .Distinct()
            .OrderBy(item => item.LeaseAreaId)
            .ThenBy(item => item.ChargeTypeId))
        {
            var type = chargeTypes[key.ChargeTypeId];
            if (!IsRent(type)) continue;

            var selection = LeaseRateSelectionPolicy.SelectForMonth(
                rows, key.LeaseAreaId, key.ChargeTypeId, regenerationStart, type.Behavior, lease.StartDate, schedule);
            if (selection.Kind != LeaseRateSelectionKind.Selected) continue;

            var previous = ratesById[selection.Row!.Id];
            if (previous.UnitValue == null || previous.KdvRate == null || previous.CalculationMethod == null) continue;

            lines.Add(new PlannedLine(previous, type.Name, areas[key.LeaseAreaId].SnapshotPath));
        }

        return new IncreasePlan(anniversary, effectiveFrom, regenerationStart, year, month, label, rate, lines);
    }

    private static bool IsRent(ChargeType type)
        => string.Equals(type.Code, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase);

    private void EnsureInScope(Lease lease)
        => Guard.Forbidden(
            !scopeReader.AreAllSpacesInScope(lease.Areas.Select(area => area.Space.Path).ToList()),
            "Bu sözleşme yetki kapsamınızın dışındadır.",
            "Lease.OutOfScope");
}
