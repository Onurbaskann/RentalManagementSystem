using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Charge;
using KiraTakip.Models.Dtos.Home;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Banking;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Home;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Reservations;
using KiraTakip.Services.Interfaces.Spaces;
using System.Globalization;

namespace KiraTakip.Services.Home;

// Kapsam alt servislerde (reader) uygulanır; bu servis kapsamlı sonuçları toplar.
public class HomeDashboardService(
    ISpaceService spaceService,
    ILeaseService leaseService,
    IChargeService chargeService,
    IPaymentService paymentService,
    IBankTransactionService bankTransactionService,
    IReservationService reservationService,
    IOperationalPolicyProvider operationalPolicyProvider,
    IBusinessClock clock,
    ILeaseTufeIncreaseService tufeIncreaseService) : IHomeDashboardService
{
    public async Task<HomeDashboardDto> GetDashboardAsync(GetHomeDashboardInput input)
    {
        var now = clock.Now;
        var today = clock.Today;
        var turkishCulture = CultureInfo.GetCultureInfo("tr-TR");

        var nodes = await spaceService.GetOccupancyNodesAsync();
        var leases = await leaseService.GetAllAsync(new GetLeasesInput());

        var activeLeases = leases.Where(lease => lease.IsActive).ToList();
        decimal AmountOf(BillingPeriod period) => activeLeases
            .Where(lease => lease.BillingPeriod == period)
            .Sum(lease => lease.MonthlyAmount);
        var totalMonthlyRevenue = AmountOf(BillingPeriod.Monthly);
        var quarterlyRevenue = AmountOf(BillingPeriod.Quarterly);
        var yearlyRevenue = AmountOf(BillingPeriod.Yearly);

        var rootNamesById = nodes
            .Where(node => node.Id == node.VisibleRootId)
            .ToDictionary(node => node.Id, node => node.Name);

        var viewModel = new HomeDashboardDto
        {
            DateLabel = today.ToString("d MMMM yyyy, dddd", turkishCulture),
            TotalRootSpaces = rootNamesById.Count,
            ActiveLeases = activeLeases.Count,
            ActiveTenantCount = activeLeases.Select(lease => lease.TenantId).Distinct().Count(),
            TotalMonthlyRevenue = totalMonthlyRevenue,
            QuarterlyRentTotal = quarterlyRevenue,
            YearlyRentTotal = yearlyRevenue,
            ProjectedAnnualRevenue = totalMonthlyRevenue * 12 + quarterlyRevenue * 4 + yearlyRevenue,
            PendingTufeIncreaseCount = await tufeIncreaseService.GetPendingCountAsync(),
        };

        // Doluluk Dağılımı — görünür kök başına aktif kiralanabilir alanların durum dağılımı
        var withRentableDescendant = SpaceOccupancyPolicy.GetIdsWithActiveRentableDescendant(
            nodes.Select(node => (node.Id, node.ParentId, node.Usage, node.IsActive)));
        var rentableNodes = nodes
            .Where(node => SpaceOccupancyPolicy.IsCountedRentableUnit(
                node.IsActive, node.Usage, withRentableDescendant.Contains(node.Id)))
            .ToList();
        var rentableByRoot = rentableNodes.ToLookup(node => node.VisibleRootId);
        var rentableCountsByRoot = new Dictionary<int, int>();
        foreach (var (rootId, rootName) in rootNamesById)
        {
            var rootNodes = rentableByRoot[rootId].ToList();
            rentableCountsByRoot[rootId] = rootNodes.Count;
            viewModel.SpaceOccupancies.Add(new DashboardSpaceOccupancy
            {
                RootSpaceId = rootId,
                RootSpaceName = rootName,
                RentableSpaceCount = rootNodes.Count,
                OccupiedSpaceCount = rootNodes.Count(node => node.State == SpaceOccupancyState.Occupied),
                EmptySpaceCount = rootNodes.Count(node => node.State == SpaceOccupancyState.Empty),
                PreAllocatedSpaceCount = rootNodes.Count(node => node.State == SpaceOccupancyState.PreAllocated),
                PartiallyOccupiedSpaceCount = rootNodes.Count(node => node.State == SpaceOccupancyState.PartiallyOccupied)
            });
        }
        viewModel.SpaceOccupancies = viewModel.SpaceOccupancies
            .OrderByDescending(occupancy => occupancy.RentableSpaceCount)
            .ToList();
        var vacantSpaces = rentableNodes
            .Where(node => node.State == SpaceOccupancyState.Empty)
            .Select(node => new VacantSpaceSummary
            {
                SpaceId = node.Id,
                RootSpaceName = rootNamesById[node.VisibleRootId],
                SpaceName = node.Name,
                RelativePath = GetRelativePath(node, rootNamesById[node.VisibleRootId]),
                Area = node.Area
            })
            .ToList();
        viewModel.RentableSpaces = viewModel.SpaceOccupancies.Sum(occupancy => occupancy.RentableSpaceCount);
        viewModel.OccupiedSpaces = viewModel.SpaceOccupancies.Sum(occupancy => occupancy.OccupiedSpaceCount);
        viewModel.VacantSpaces = viewModel.SpaceOccupancies.Sum(occupancy => occupancy.EmptySpaceCount);
        viewModel.PreAllocatedSpaces = viewModel.SpaceOccupancies.Sum(occupancy => occupancy.PreAllocatedSpaceCount);
        viewModel.PartiallyOccupiedSpaces = viewModel.SpaceOccupancies.Sum(occupancy => occupancy.PartiallyOccupiedSpaceCount);
        viewModel.OccupancyCountRate = viewModel.RentableSpaces > 0
            ? Math.Round((decimal)viewModel.OccupiedSpaces / viewModel.RentableSpaces * 100m, 1)
            : 0m;

        // Süresi Dolmak Üzere — durum özeti + ortalama süre özeti
        var leaseStatusLabels = new Dictionary<LeaseStatus, string>
        {
            [LeaseStatus.Active] = "Aktif",
            [LeaseStatus.Draft] = "Taslak",
            [LeaseStatus.RevisionRequested] = "Revizyon İstenen",
            [LeaseStatus.Ended] = "Sona Erdi",
            [LeaseStatus.Terminated] = "Feshedildi"
        };
        viewModel.LeaseStatusDistribution = leases
            .GroupBy(lease => lease.Status)
            .ToDictionary(
                group => leaseStatusLabels.TryGetValue(group.Key, out var label) ? label : group.Key.ToString(),
                group => group.Count());
        viewModel.AverageLeaseDurationMonths = leases.Count > 0
            ? Math.Round(leases.Average(lease => (lease.EndDate - lease.StartDate).TotalDays / 30.44), 1)
            : 0;

        viewModel.RenewalsThisMonth = leases
            .Count(lease => lease.IsActive && lease.EndDate.Year == now.Year && lease.EndDate.Month == now.Month);

        viewModel.ExpiringLeases = leases
            .Where(lease => lease.IsActive
                && lease.RemainingDays <= operationalPolicyProvider.Current.DashboardExpiringLeaseLookaheadDays)
            .OrderBy(lease => lease.EndDate)
            .Take(5)
            .Select(lease => new ExpiringLeaseSummary
            {
                LeaseId = lease.Id,
                TenantName = lease.TenantDisplayName,
                SpaceName = lease.SpaceName,
                RemainingDays = lease.RemainingDays,
                EndDate = lease.EndDate
            }).ToList();

        viewModel.VacantSpaceSummaries = vacantSpaces.Take(5).ToList();

        if (input.IncludePayment)
        {
            viewModel.HasPaymentAccess = true;
            await chargeService.UpdateDelaysAsync();
            var charges = await chargeService.GetListAsync(new GetChargesInput());
            var chargesThisMonth = charges
                .Where(charge => charge.PeriodStart.Year == now.Year && charge.PeriodStart.Month == now.Month)
                .ToList();

            viewModel.ExpectedCollectionThisMonth = chargesThisMonth.Sum(charge => charge.TotalAmount);
            viewModel.CollectedThisMonth = chargesThisMonth.Sum(charge => charge.PaidAmount);
            viewModel.OverdueChargeCount = charges.Count(charge => charge.Status == ChargeStatus.Overdue);
            viewModel.TotalOverdueAmount = charges
                .Where(charge => charge.Status == ChargeStatus.Overdue)
                .Sum(charge => charge.TotalAmount - charge.PaidAmount);

            var payments = await paymentService.GetAllAsync(new GetPaymentsInput());
            viewModel.PendingPaymentApprovalCount = payments.Count(payment => payment.Status == PaymentStatus.PendingApproval);

            viewModel.UnmatchedBankTransactionCount = await bankTransactionService.GetUnmatchedCountAsync();

            viewModel.ManualChargeTotalThisMonth = chargesThisMonth
                .Where(charge => charge.SourceType == ChargeSourceType.Manual && charge.Status != ChargeStatus.Cancelled)
                .Sum(charge => charge.TotalAmount);
            viewModel.ReservationRevenueThisMonth = chargesThisMonth
                .Where(charge => charge.SourceType == ChargeSourceType.Reservation && charge.Status != ChargeStatus.Cancelled)
                .Sum(charge => charge.TotalAmount);

            var reservations = await reservationService.GetAllAsync();
            viewModel.UntransferredReservationCount = reservations
                .Count(reservation => reservation.Status == ReservationStatus.Confirmed
                    && reservation.TotalAmount > 0
                    && reservation.ChargeId == null);

            // --- Redesign metrikleri ---
            var sixMonthStart = new DateTime(today.Year, today.Month, 1).AddMonths(-5);

            // Gelir Kırılımı pastası — son 6 ay, kalem tipine göre toplam tahsilat
            viewModel.ChargeTypeRevenueBreakdown = charges
                .Where(charge => charge.PeriodStart >= sixMonthStart && charge.Status != ChargeStatus.Cancelled)
                .SelectMany(charge => charge.LineItems)
                .GroupBy(lineItem => lineItem.ChargeTypeName)
                .Select(group => new DashboardChargeTypeTotal
                {
                    ChargeTypeName = group.Key,
                    TotalCollected = group.Sum(lineItem => lineItem.PaidAmount)
                })
                .OrderByDescending(item => item.TotalCollected)
                .ToList();

            // Aylık Kira Geliri kartı — kaynak (Tümü/Sözleşme/Manuel/Rezervasyon) × zaman aralığı
            // (3/6/12 ay) kombinasyonları; kalemlerin toplamı, KDV dahil, tahakkuk dönemine göre.
            List<DashboardMonthlyRevenueTrendRow> BuildTrendRows(IEnumerable<ChargeListItemDto> scopedCharges, int monthCount)
            {
                var windowStart = new DateTime(today.Year, today.Month, 1).AddMonths(-(monthCount - 1));
                var groups = scopedCharges
                    .Where(charge => charge.PeriodStart >= windowStart && charge.Status != ChargeStatus.Cancelled)
                    .GroupBy(charge => new { charge.PeriodStart.Year, charge.PeriodStart.Month })
                    .ToDictionary(
                        group => (group.Key.Year, group.Key.Month),
                        group => (
                            Expected: group.Sum(charge => charge.TotalAmount),
                            Collected: group.Sum(charge => charge.PaidAmount)));

                var rows = new List<DashboardMonthlyRevenueTrendRow>();
                for (var monthOffset = monthCount - 1; monthOffset >= 0; monthOffset--)
                {
                    var month = new DateTime(today.Year, today.Month, 1).AddMonths(-monthOffset);
                    var bucket = groups.TryGetValue((month.Year, month.Month), out var value)
                        ? value
                        : (Expected: 0m, Collected: 0m);
                    rows.Add(new DashboardMonthlyRevenueTrendRow
                    {
                        MonthLabel = turkishCulture.DateTimeFormat.GetAbbreviatedMonthName(month.Month),
                        Amount = bucket.Expected,
                        CollectedAmount = bucket.Collected,
                        CollectionRatePercent = bucket.Expected > 0
                            ? Math.Round(bucket.Collected / bucket.Expected * 100m, 1)
                            : null
                    });
                }

                rows.Reverse(); // en yeni ay üstte
                return rows;
            }

            DashboardRevenueTrendSet BuildTrendSet(IEnumerable<ChargeListItemDto> scopedCharges)
            {
                var scopedList = scopedCharges as List<ChargeListItemDto> ?? scopedCharges.ToList();
                return new DashboardRevenueTrendSet
                {
                    Months3 = BuildTrendRows(scopedList, 3),
                    Months6 = BuildTrendRows(scopedList, 6),
                    Months12 = BuildTrendRows(scopedList, 12)
                };
            }

            viewModel.RevenueTrendAll = BuildTrendSet(charges);
            viewModel.RevenueTrendLease = BuildTrendSet(charges.Where(charge => charge.SourceType == ChargeSourceType.Lease));
            viewModel.RevenueTrendManual = BuildTrendSet(charges.Where(charge => charge.SourceType == ChargeSourceType.Manual));
            viewModel.RevenueTrendReservation = BuildTrendSet(charges.Where(charge => charge.SourceType == ChargeSourceType.Reservation));

            // Kartın üst tutarı çizelgenin son (en güncel ay) noktasıyla birebir aynı olsun (varsayılan: Tümü + 6 Ay)
            var latestRevenueTrend = viewModel.RevenueTrendAll.Months6.FirstOrDefault();
            viewModel.MonthlyRevenueCollectionRate = latestRevenueTrend?.CollectionRatePercent ?? 0m;

            // Tahsilat oranı — son 30 gün vade dolan tahakkuklar
            var thirtyDaysAgo = today.AddDays(-30);
            var lastThirtyDays = charges
                .Where(charge => charge.DueDate >= thirtyDaysAgo
                    && charge.DueDate <= today
                    && charge.Status != ChargeStatus.Cancelled)
                .ToList();
            var expectedLastThirtyDays = lastThirtyDays.Sum(charge => charge.TotalAmount);
            var collectedLastThirtyDays = lastThirtyDays.Sum(charge => charge.PaidAmount);
            viewModel.ThirtyDayCollectionRate = expectedLastThirtyDays > 0
                ? Math.Round(collectedLastThirtyDays / expectedLastThirtyDays * 100m, 1)
                : 0m;

            // Bugün vade dolan
            var chargesDueToday = charges.Where(charge => charge.DueDate.Date == today
                && (charge.Status == ChargeStatus.Pending
                    || charge.Status == ChargeStatus.PartiallyPaid
                    || charge.Status == ChargeStatus.Overdue))
                .ToList();
            viewModel.ChargesDueTodayCount = chargesDueToday.Count;
            viewModel.ChargesDueTodayAmount = chargesDueToday.Sum(charge => charge.TotalAmount - charge.PaidAmount);

            // Top 5 gelir getiren kök alan (son 12 ay charge dönemleri, ödenen tutara göre)
            var lastYear = today.AddYears(-1);
            viewModel.TopRevenueRootSpaces = charges
                .Where(charge => charge.PeriodStart >= lastYear && charge.PaidAmount > 0 && !string.IsNullOrEmpty(charge.SpacePath))
                .Select(charge => (Charge: charge, RootId: rootNamesById.Keys
                    .FirstOrDefault(rootId => charge.SpacePath!.Contains($"/{rootId}/"))))
                .Where(item => item.RootId != 0)
                .GroupBy(item => item.RootId)
                .Select(group => new DashboardRootSpaceRevenue
                {
                    RootSpaceId = group.Key,
                    RootSpaceName = rootNamesById[group.Key],
                    TotalCollected = group.Sum(item => item.Charge.PaidAmount),
                    RentableSpaceCount = rentableCountsByRoot.TryGetValue(group.Key, out var rentableCount) ? rentableCount : 0
                })
                .OrderByDescending(root => root.TotalCollected)
                .Take(5)
                .ToList();

            viewModel.TopRevenueTenants = charges
                .Where(charge => charge.PeriodStart >= lastYear && charge.PaidAmount > 0)
                .GroupBy(charge => new
                {
                    TenantId = charge.TenantId,
                    TenantName = charge.TenantDisplayName ?? "—"
                })
                .Select(group => new DashboardTenantRevenue
                {
                    TenantId = group.Key.TenantId,
                    TenantName = group.Key.TenantName,
                    TotalCollected = group.Sum(charge => charge.PaidAmount),
                    LeaseCount = group.Select(charge => charge.LeaseId).Distinct().Count()
                })
                .OrderByDescending(tenant => tenant.TotalCollected)
                .Take(5)
                .ToList();

            viewModel.TopRevenueStores = payments
                .Where(payment => payment.PaymentDate >= lastYear && payment.Status == PaymentStatus.Approved
                    && payment.StoreId.HasValue)
                .GroupBy(payment => new { payment.StoreId, payment.StoreName })
                .Select(group => new DashboardStoreRevenue
                {
                    StoreId = group.Key.StoreId!.Value,
                    StoreName = group.Key.StoreName,
                    TotalCollected = group.Sum(payment => payment.Amount),
                    PaymentCount = group.Count()
                })
                .OrderByDescending(store => store.TotalCollected)
                .Take(5)
                .ToList();

            viewModel.RiskyTenants = charges
                .Where(charge => charge.DueDate < today && charge.TotalAmount > charge.PaidAmount && charge.Status != ChargeStatus.Cancelled)
                .GroupBy(charge => new { charge.TenantId, TenantName = charge.TenantDisplayName ?? "—" })
                .Select(group => new DashboardRiskyTenant
                {
                    TenantId = group.Key.TenantId,
                    TenantName = group.Key.TenantName,
                    OverdueAmount = group.Sum(charge => charge.TotalAmount - charge.PaidAmount),
                    OverdueChargeCount = group.Count()
                })
                .OrderByDescending(tenant => tenant.OverdueAmount)
                .Take(5)
                .ToList();
        }

        return viewModel;
    }

    private const string PathSeparator = " / ";

    private static string GetRelativePath(SpaceOccupancyNodeDto node, string rootName)
    {
        var prefix = rootName + PathSeparator;
        return node.Id == node.VisibleRootId || !node.NamePath.StartsWith(prefix, StringComparison.Ordinal)
            ? node.Name
            : node.NamePath[prefix.Length..];
    }
}
