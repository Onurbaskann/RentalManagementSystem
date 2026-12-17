using KiraTakip.Data;
using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Common;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Reports;
using Microsoft.EntityFrameworkCore;
using KiraTakip.Models.Dtos.Charge;
using KiraTakip.Models.Dtos.Report;
using KiraTakip.Models.Dtos.TenantPanel;
using KiraTakip.Models.Dtos.ChargeReminder;

namespace KiraTakip.Repositories.Charges;

public class ChargeRepository : RepositoryBase<Charge>, IChargeRepository
{
    public ChargeRepository(ApplicationDbContext ctx) : base(ctx) { }

    // ── Listeleme (DTO) ───────────────────────────────────────────────────
    public async Task<List<ChargeListItemDto>> GetListAsync(int? leaseId, SpaceAccessScope scope)
    {
        IQueryable<Charge> q = _dbSet.AsNoTracking();

        if (leaseId.HasValue)
            q = q.Where(t => t.LeaseId == leaseId.Value);

        q = ApplyScope(q, scope);

        return await FillLeaseSpacesAsync(await q.OrderByDescending(t => t.PeriodStart)
                      .Select(t => new ChargeListItemDto
                      {
                          Id = t.Id,
                          ChargeNo = t.ChargeNo,
                          LeaseId = t.LeaseId,
                          TenantId = t.TenantId,
                          TenantDisplayName = t.Tenant.Name,
                          SpaceId = t.SpaceId,
                          SpaceName = t.Space!.Name,
                          SpacePath = t.Space!.Path,
                          PeriodStart = t.PeriodStart,
                          PeriodEnd = t.PeriodEnd,
                          PeriodMonths = t.SourceType == ChargeSourceType.Lease && t.Lease != null ? (int)t.Lease.BillingPeriod : 1,
                          DueDate = t.DueDate,
                          TotalAmount = t.TotalAmount,
                          PaidAmount = t.PaidAmount,
                          Status = t.Status,
                          SourceType = t.SourceType,
                          PendingPaymentCount = _ctx.PaymentAllocations.IgnoreQueryFilters()
                              .Count(o => o.ChargeId == t.Id && !o.IsDeleted && o.Status == PaymentStatus.PendingApproval),
                          LineItems = t.LineItems.Select(k => new ChargeLineItemDto
                          {
                              Id = k.Id,
                              ChargeTypeId = k.ChargeTypeId,
                              ChargeTypeCode = k.ChargeType.Code,
                              ChargeTypeSortOrder = k.ChargeType.SortOrder,
                              ChargeTypeName = k.ChargeType.Name,
                              Description = k.Description,
                              CalculationMethod = k.CalculationMethod,
                              UnitValue = k.UnitValue,
                              Multiplier = k.Multiplier,
                              Amount = k.Amount,
                              KdvRate = k.KdvRate,
                              VatAmount = k.KdvAmount,
                              TotalAmount = k.TotalAmount,
                              PaidAmount = k.PaidAmount,
                              PendingAmount = k.Allocations
                                  .Where(o => o.Status == PaymentStatus.PendingApproval)
                                  .Sum(o => (decimal?)o.Amount) ?? 0m,
                              SourceType = k.SourceType,
                              Details = k.Details
                                  .OrderBy(detail => detail.LeaseAreaId)
                                  .Select(detail => new ChargeLineItemDetailDto
                                  {
                                      Id = detail.Id,
                                      LeaseAreaId = detail.LeaseAreaId,
                                      SpaceName = detail.LeaseArea.SnapshotName,
                                      SpacePath = detail.LeaseArea.SnapshotPath,
                                      CalculationMethod = detail.CalculationMethod,
                                      UnitValue = detail.UnitValue,
                                      Multiplier = detail.Multiplier,
                                      KdvRate = detail.KdvRate,
                                      Amount = detail.Amount,
                                      VatAmount = detail.KdvAmount
                                  }).ToList()
                          }).ToList()
                      })
                      .ToListAsync());
    }

    // ── Sayfalı listeleme (DTO) ───────────────────────────────────────────
    public async Task<PagedResult<ChargeListItemDto>> GetPagedListAsync(TableQuery q, int? leaseId, SpaceAccessScope scope, int? spaceId = null)
    {
        IQueryable<Charge> query = _dbSet.AsNoTracking();

        if (leaseId.HasValue)
            query = query.Where(t => t.LeaseId == leaseId.Value);

        query = ApplyScope(query, scope);

        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var s = q.Q.Trim();
            query = query.Where(ChargeSpaceQueries.Or(
                t => EF.Functions.Like(t.Tenant.Name, $"%{s}%") ||
                     EF.Functions.Like(t.ChargeNo, $"%{s}%"),
                ChargeSpaceQueries.AnySpace(space => EF.Functions.Like(space.Name, $"%{s}%"))));
        }

        if (q.From.HasValue) query = query.Where(t => t.DueDate >= q.From.Value);
        if (q.To.HasValue) query = query.Where(t => t.DueDate <= q.To.Value);
        if (q.Min.HasValue) query = query.Where(t => t.TotalAmount >= q.Min.Value);
        if (q.Max.HasValue) query = query.Where(t => t.TotalAmount <= q.Max.Value);
        if (spaceId.HasValue)
        {
            // Seçilen alan + altındaki alanlar (eski taşınmaz/birim filtresinin karşılığı).
            var selectedPath = await _ctx.Spaces.AsNoTracking()
                .Where(space => space.Id == spaceId.Value)
                .Select(space => space.Path)
                .FirstOrDefaultAsync();
            query = selectedPath == null
                ? query.Where(t => false)
                : query.Where(ChargeSpaceQueries.AnySpace(space => space.Path.StartsWith(selectedPath)));
        }
        if (q.TenantId.HasValue) query = query.Where(t => t.TenantId == q.TenantId.Value);
        if (q.Year.HasValue) query = query.Where(t => t.PeriodStart.Year == q.Year.Value);

        if (!string.IsNullOrWhiteSpace(q.Source))
        {
            ChargeSourceType? kt = q.Source.ToLower() switch
            {
                "manuel" => ChargeSourceType.Manual,
                "lease" => ChargeSourceType.Lease,
                "reservation" => ChargeSourceType.Reservation,
                _ => null
            };
            if (kt.HasValue) query = query.Where(t => t.SourceType == kt.Value);
        }

        if (!string.IsNullOrWhiteSpace(q.Status) && q.Status != "tum")
        {
            if (q.Status == "odeme_onay")
            {
                query = query.Where(t => t.Allocations.Any(o =>
                    o.Status == PaymentStatus.PendingApproval &&
                    o.PaymentSourceType != PaymentSourceType.VirtualPos));
            }
            else if (q.Status == "iptal")
            {
                query = query.Where(t => t.Status == ChargeStatus.Cancelled);
            }
            else
            {
                ChargeStatus? d = q.Status.ToLower() switch
                {
                    "bekliyor" => ChargeStatus.Pending,
                    "kismi" => ChargeStatus.PartiallyPaid,
                    "tamodendi" => ChargeStatus.Paid,
                    "gecikti" => ChargeStatus.Overdue,
                    _ => null
                };
                if (d.HasValue) query = query.Where(t => t.Status == d.Value);
            }
        }
        else
        {
            query = query.Where(t => t.Status != ChargeStatus.Cancelled);
        }

        var itemsQuery = query.OrderByDescending(t => t.PeriodStart)
                              .ThenByDescending(t => t.Id)
                               .Select(t => new ChargeListItemDto
                               {
                                   Id = t.Id,
                                   ChargeNo = t.ChargeNo,
                                   LeaseId = t.LeaseId,
                                   TenantId = t.TenantId,
                                   TenantDisplayName = t.Tenant.Name,
                                   SpaceId = t.SpaceId,
                                   SpaceName = t.Space!.Name,
                                   SpacePath = t.Space!.Path,
                                   PeriodStart = t.PeriodStart,
                                   PeriodEnd = t.PeriodEnd,
                                   PeriodMonths = t.SourceType == ChargeSourceType.Lease && t.Lease != null ? (int)t.Lease.BillingPeriod : 1,
                                   DueDate = t.DueDate,
                                   TotalAmount = t.TotalAmount,
                                   PaidAmount = t.PaidAmount,
                                   Status = t.Status,
                                   SourceType = t.SourceType,
                                   PendingPaymentCount = t.Allocations.Count(o => o.Status == PaymentStatus.PendingApproval),
                                   LineItems = t.LineItems.Select(k => new ChargeLineItemDto
                                   {
                                       Id = k.Id,
                                       ChargeTypeId = k.ChargeTypeId,
                                       ChargeTypeCode = k.ChargeType.Code,
                                       ChargeTypeSortOrder = k.ChargeType.SortOrder,
                                       ChargeTypeName = k.ChargeType.Name,
                                       Description = k.Description,
                                       CalculationMethod = k.CalculationMethod,
                                       UnitValue = k.UnitValue,
                                       Multiplier = k.Multiplier,
                                       Amount = k.Amount,
                                       KdvRate = k.KdvRate,
                                       VatAmount = k.KdvAmount,
                                       TotalAmount = k.TotalAmount,
                                       PaidAmount = k.PaidAmount,
                                       PendingAmount = k.Allocations
                                           .Where(o => o.Status == PaymentStatus.PendingApproval)
                                           .Sum(o => (decimal?)o.Amount) ?? 0m,
                                       SourceType = k.SourceType,
                                       Details = k.Details
                                           .OrderBy(detail => detail.LeaseAreaId)
                                           .Select(detail => new ChargeLineItemDetailDto
                                           {
                                               Id = detail.Id,
                                               LeaseAreaId = detail.LeaseAreaId,
                                               SpaceName = detail.LeaseArea.SnapshotName,
                                               SpacePath = detail.LeaseArea.SnapshotPath,
                                               CalculationMethod = detail.CalculationMethod,
                                               UnitValue = detail.UnitValue,
                                               Multiplier = detail.Multiplier,
                                               KdvRate = detail.KdvRate,
                                               Amount = detail.Amount,
                                               VatAmount = detail.KdvAmount
                                           }).ToList()
                                   }).ToList()
                               });

        return await FillLeaseSpacesAsync(await GetPagedResultAsync(query, itemsQuery, q));
    }

    public async Task<PagedResult<ChargeListItemDto>> GetTenantPagedListAsync(
        GetTenantChargeIndexInput input,
        SpaceAccessScope scope)
    {
        var filter = input.Query;
        var query = _dbSet
            .AsNoTracking()
            .Where(charge => charge.TenantId == input.TenantId
                && charge.Status != ChargeStatus.Cancelled);

        query = ApplyScope(query, scope);

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            // Not: Tenant.Name buraya dahil edilmez — bu sorguda charge.TenantId zaten sabit
            // (satır 197), yani tüm satırların Tenant.Name'i aynı: arama terimi kiracının
            // kendi adıyla eşleşirse OR koşulu tüm sonuç kümesini true yapar ve alan
            // filtresini devre dışı bırakırdı.
            var search = filter.Search.Trim();
            query = query.Where(ChargeSpaceQueries.AnySpace(space => EF.Functions.Like(space.Name, $"%{search}%")));
        }

        if (filter.SpaceId.HasValue)
            query = query.Where(ChargeSpaceQueries.AnySpace(space => space.Id == filter.SpaceId.Value));
        if (filter.Year.HasValue)
            query = query.Where(charge => charge.PeriodStart.Year == filter.Year.Value);

        if (!string.IsNullOrWhiteSpace(filter.Source))
        {
            var sourceType = filter.Source switch
            {
                "manuel" => ChargeSourceType.Manual,
                "lease" => ChargeSourceType.Lease,
                "reservation" => ChargeSourceType.Reservation,
                _ => (ChargeSourceType?)null
            };
            if (sourceType.HasValue)
                query = query.Where(charge => charge.SourceType == sourceType.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Status) && filter.Status != "tum")
        {
            query = filter.Status switch
            {
                "odeme_onay" => query.Where(charge => charge.Allocations.Any(payment =>
                    payment.Status == PaymentStatus.PendingApproval
                    && payment.PaymentSourceType != PaymentSourceType.VirtualPos)),
                "gecikti" => query.Where(charge => charge.DueDate < input.Today
                    && charge.TotalAmount > charge.PaidAmount),
                "tamodendi" => query.Where(charge => charge.PaidAmount >= charge.TotalAmount),
                "kismi" => query.Where(charge => charge.DueDate >= input.Today
                    && charge.PaidAmount > 0
                    && charge.PaidAmount < charge.TotalAmount),
                "bekliyor" => query.Where(charge => charge.DueDate >= input.Today
                    && charge.PaidAmount <= 0
                    && charge.TotalAmount > charge.PaidAmount),
                _ => query
            };
        }

        var itemsQuery = query
            .OrderByDescending(charge => charge.PeriodStart)
            .ThenByDescending(charge => charge.Id)
            .Select(charge => new ChargeListItemDto
            {
                Id = charge.Id,
                ChargeNo = charge.ChargeNo,
                LeaseId = charge.LeaseId,
                TenantId = charge.TenantId,
                TenantDisplayName = charge.Tenant.Name,
                SpaceId = charge.SpaceId,
                SpaceName = charge.Space!.Name,
                SpacePath = charge.Space!.Path,
                PeriodStart = charge.PeriodStart,
                PeriodEnd = charge.PeriodEnd,
                PeriodMonths = charge.SourceType == ChargeSourceType.Lease && charge.Lease != null ? (int)charge.Lease.BillingPeriod : 1,
                DueDate = charge.DueDate,
                TotalAmount = charge.TotalAmount,
                PaidAmount = charge.PaidAmount,
                Status = charge.PaidAmount >= charge.TotalAmount
                    ? ChargeStatus.Paid
                    : charge.DueDate < input.Today
                        ? ChargeStatus.Overdue
                        : charge.PaidAmount > 0
                            ? ChargeStatus.PartiallyPaid
                            : ChargeStatus.Pending,
                SourceType = charge.SourceType,
                PendingPaymentCount = charge.Allocations.Count(payment =>
                    payment.Status == PaymentStatus.PendingApproval),
                PendingPaymentAmount = charge.Allocations
                    .Where(payment => payment.Status == PaymentStatus.PendingApproval)
                    .Sum(payment => (decimal?)payment.Amount) ?? 0m,
                LineItems = charge.LineItems.Select(lineItem => new ChargeLineItemDto
                {
                    Id = lineItem.Id,
                    ChargeTypeId = lineItem.ChargeTypeId,
                    ChargeTypeCode = lineItem.ChargeType.Code,
                    ChargeTypeSortOrder = lineItem.ChargeType.SortOrder,
                    ChargeTypeName = lineItem.ChargeType.Name,
                    Description = lineItem.Description,
                    CalculationMethod = lineItem.CalculationMethod,
                    UnitValue = lineItem.UnitValue,
                    Multiplier = lineItem.Multiplier,
                    Amount = lineItem.Amount,
                    KdvRate = lineItem.KdvRate,
                    VatAmount = lineItem.KdvAmount,
                    TotalAmount = lineItem.TotalAmount,
                    PaidAmount = lineItem.PaidAmount,
                    PendingAmount = lineItem.Allocations
                        .Where(allocation => allocation.Status == PaymentStatus.PendingApproval)
                        .Sum(allocation => (decimal?)allocation.Amount) ?? 0m,
                    SourceType = lineItem.SourceType,
                    Details = lineItem.Details
                        .OrderBy(detail => detail.LeaseAreaId)
                        .Select(detail => new ChargeLineItemDetailDto
                        {
                            Id = detail.Id,
                            LeaseAreaId = detail.LeaseAreaId,
                            SpaceName = detail.LeaseArea.SnapshotName,
                            SpacePath = detail.LeaseArea.SnapshotPath,
                            CalculationMethod = detail.CalculationMethod,
                            UnitValue = detail.UnitValue,
                            Multiplier = detail.Multiplier,
                            KdvRate = detail.KdvRate,
                            Amount = detail.Amount,
                            VatAmount = detail.KdvAmount
                        }).ToList()
                }).ToList()
            });

        return await FillLeaseSpacesAsync(await GetPagedResultAsync(query, itemsQuery, filter.Page, filter.Size));
    }

    // ── Detay (DTO) ───────────────────────────────────────────────────────
    public async Task<ChargeDetailDto?> GetDetailsAsync(int id)
    {
        return await FillDetailSpacesAsync(await CreateDetailsQuery()
            .Where(charge => charge.Id == id)
            .FirstOrDefaultAsync());
    }

    public async Task<ChargeDetailDto?> GetTenantDetailsAsync(
        int chargeId,
        int tenantId,
        SpaceAccessScope scope)
    {
        var source = ApplyScope(
            _dbSet.AsNoTracking().Where(charge => charge.Id == chargeId && charge.TenantId == tenantId),
            scope);

        return await FillDetailSpacesAsync(await CreateDetailsQuery(source).FirstOrDefaultAsync());
    }

    private async Task<ChargeDetailDto?> FillDetailSpacesAsync(ChargeDetailDto? detail)
    {
        if (detail?.LeaseId == null)
            return detail;

        detail.Spaces = await GetLeaseSpacesAsync(detail.LeaseId.Value);
        if (detail.SpaceId == null && detail.Spaces.Count > 0)
        {
            detail.SpaceId = detail.Spaces[0].SpaceId;
            detail.SpaceName = detail.Spaces[0].Name;
            detail.SpacePath = detail.Spaces[0].Path;
            detail.AreaCount = detail.Spaces.Count;
        }
        return detail;
    }
    private IQueryable<ChargeDetailDto> CreateDetailsQuery(IQueryable<Charge>? source = null)
    {
        return (source ?? _dbSet.AsNoTracking())
                           .Select(t => new ChargeDetailDto
                           {
                               Id = t.Id,
                               ChargeNo = t.ChargeNo,
                               LeaseId = t.LeaseId,
                               LeaseNo = t.Lease != null ? t.Lease.LeaseNo : null,
                               TenantId = t.TenantId,
                               TenantDisplayName = t.Tenant.Name,
                               SpaceId = t.SpaceId,
                               SpaceName = t.Space!.Name,
                               SpacePath = t.Space!.Path,
                               PeriodStart = t.PeriodStart,
                               PeriodMonths = t.SourceType == ChargeSourceType.Lease && t.Lease != null ? (int)t.Lease.BillingPeriod : 1,
                               PeriodEnd = t.PeriodEnd,
                               DueDate = t.DueDate,
                               ExpectedAmount = t.ExpectedAmount,
                               VatAmount = t.KdvAmount,
                               TotalAmount = t.TotalAmount,
                               PaidAmount = t.PaidAmount,
                               Status = t.Status,
                               SourceType = t.SourceType,
                               CreatedAt = t.CreatedAt,
                               LineItems = t.LineItems.Select(k => new ChargeLineItemDto
                               {
                                   Id = k.Id,
                                   ChargeTypeId = k.ChargeTypeId,
                                   ChargeTypeCode = k.ChargeType.Code,
                                   ChargeTypeSortOrder = k.ChargeType.SortOrder,
                                   ChargeTypeName = k.ChargeType.Name,
                                   Description = k.Description,
                                   CalculationMethod = k.CalculationMethod,
                                   UnitValue = k.UnitValue,
                                   Multiplier = k.Multiplier,
                                   Amount = k.Amount,
                                   KdvRate = k.KdvRate,
                                   VatAmount = k.KdvAmount,
                                   TotalAmount = k.TotalAmount,
                                   PaidAmount = k.PaidAmount,
                                   PendingAmount = k.Allocations
                                       .Where(o => o.Status == PaymentStatus.PendingApproval)
                                       .Sum(o => (decimal?)o.Amount) ?? 0m,
                                   SourceType = k.SourceType,
                                   Details = k.Details
                                       .OrderBy(d => d.LeaseAreaId)
                                       .Select(d => new ChargeLineItemDetailDto
                                       {
                                           Id = d.Id,
                                           LeaseAreaId = d.LeaseAreaId,
                                           SpaceName = d.LeaseArea.SnapshotName,
                                           SpacePath = d.LeaseArea.SnapshotPath,
                                           CalculationMethod = d.CalculationMethod,
                                           UnitValue = d.UnitValue,
                                           Multiplier = d.Multiplier,
                                           KdvRate = d.KdvRate,
                                           Amount = d.Amount,
                                           VatAmount = d.KdvAmount
                                       }).ToList()
                               }).ToList(),
                               Allocations = t.Allocations.Select(o => new PaymentAllocationDto
                               {
                                   Id = o.Id,
                                   ChargeLineItemId = o.ChargeLineItemId,
                                   ChargeLineItemDescription = o.ChargeLineItem.Description,
                                   ChargeTypeName = o.ChargeLineItem.ChargeType.Name,
                                   PaymentDate = o.PaymentDate,
                                   Amount = o.Amount,
                                   PaymentChannel = o.PaymentChannel,
                                   Status = o.Status,
                                   EntryDate = o.EntryDate,
                                   Description = o.Description,
                                   RejectionReason = o.RejectionReason
                               }).ToList()
                           });
    }

    public async Task<ChargeIndexOptionsDto> GetIndexOptionsAsync(GetChargeIndexOptionsInput input, SpaceAccessScope scope)
    {
        var spaces = await LoadSpaceOptionsAsync(scope, activeOnly: false);

        var optionCharges = ApplyScope(_dbSet.AsNoTracking(), scope);
        var tenantOptions = await optionCharges
            .Select(charge => new
            {
                Id = charge.TenantId,
                DisplayName = charge.Tenant.Name
            })
            .Distinct()
            .OrderBy(tenant => tenant.DisplayName)
            .ToListAsync();
        var tenants = tenantOptions
            .Select(tenant => new ChargeTenantFilterDto(tenant.Id, tenant.DisplayName))
            .ToList();
        var availableYears = await optionCharges
            .Select(charge => charge.PeriodStart.Year)
            .Distinct()
            .OrderByDescending(year => year)
            .ToListAsync();

        var cancelledCount = 0;
        if (string.IsNullOrWhiteSpace(input.Status) || input.Status == "tum")
        {
            cancelledCount = await optionCharges
                .CountAsync(charge => charge.Status == ChargeStatus.Cancelled);
        }

        return new ChargeIndexOptionsDto(spaces, tenants, availableYears, cancelledCount);
    }

    public async Task<TenantChargeOverviewDto> GetTenantChargeOverviewAsync(
        int tenantId,
        DateTime today,
        SpaceAccessScope scope)
    {
        var query = ApplyScope(
            _dbSet.AsNoTracking().Where(charge => charge.TenantId == tenantId),
            scope);
        var activeCharges = query.Where(charge => charge.Status != ChargeStatus.Cancelled);

        var totalChargeAmount = await activeCharges
            .SumAsync(charge => (decimal?)charge.TotalAmount) ?? 0m;
        var remainingDebtAmount = await activeCharges
            .Where(charge => charge.TotalAmount > charge.PaidAmount)
            .SumAsync(charge => (decimal?)(charge.TotalAmount - charge.PaidAmount)) ?? 0m;
        var overdueRemainingAmount = await activeCharges
            .Where(charge => charge.DueDate < today
                && charge.TotalAmount > charge.PaidAmount)
            .SumAsync(charge => (decimal?)(charge.TotalAmount - charge.PaidAmount)) ?? 0m;
        var availableYears = await query
            .Select(charge => charge.PeriodStart.Year)
            .Distinct()
            .OrderByDescending(year => year)
            .ToListAsync();

        return new TenantChargeOverviewDto(
            totalChargeAmount,
            remainingDebtAmount,
            overdueRemainingAmount,
            availableYears);
    }
    // Gelir raporu beklenen + gecikme bloğu: alan payı (K33/K49/K56) hesabı RevenueShareReportQueries'te.
    // Mağaza kavramı burada yok (yalnız gerçekleşen ödemeler mağazaya bağlanır, bkz. PaymentAllocationRepository).
    public Task<MonthlyCollectionReportDto> GetMonthlyCollectionReportAsync(
        GetMonthlyCollectionReportInput input,
        SpaceAccessScope scope)
        => new RevenueShareReportQueries(_ctx).GetMonthlyAsync(input, scope);

    // Gecikme bloğu — seçilen yıldan önceki, vadesi geçmiş ve açık bakiyeli kalemlerin kapsam payı (beklenen - tahsil).
    public Task<PriorYearsOverdueSummary> GetPriorYearsOverdueAsync(
        GetMonthlyCollectionReportInput input,
        SpaceAccessScope scope)
        => new RevenueShareReportQueries(_ctx).GetPriorYearsOverdueAsync(input, scope);

    // ── Manuel Borç — DTO ─────────────────────────────────────────────────
    public async Task<int> GetCancelledManualChargeCountAsync(
        SpaceAccessScope scope)
    {
        IQueryable<Charge> q = _dbSet.AsNoTracking()
            .Where(t => t.SourceType == ChargeSourceType.Manual && t.Status == ChargeStatus.Cancelled);

        q = ApplyScope(q, scope);

        return await q.CountAsync();
    }

    public async Task<PagedResult<ManualChargeListItemDto>> GetManualChargePagedListAsync(
        TableQuery tableQuery,
        SpaceAccessScope scope,
        string? relation = null,
        int? leaseId = null)
    {
        IQueryable<Charge> query = _dbSet.AsNoTracking()
            .Where(charge => charge.SourceType == ChargeSourceType.Manual);

        query = ApplyScope(query, scope);

        if (leaseId.HasValue)
            query = query.Where(charge => charge.LeaseId == leaseId.Value);

        if (!string.IsNullOrWhiteSpace(relation))
        {
            if (relation == "sozlesmeli")
                query = query.Where(charge => charge.LeaseId != null);
            else if (relation == "sozlesmesiz")
                query = query.Where(charge => charge.LeaseId == null);
        }

        if (!string.IsNullOrWhiteSpace(tableQuery.Status) && tableQuery.Status != "tum")
        {
            if (tableQuery.Status == "iptal")
            {
                query = query.Where(charge => charge.Status == ChargeStatus.Cancelled);
            }
            else
            {
                query = query.Where(charge => charge.Status != ChargeStatus.Cancelled);
                var filteredStatus = tableQuery.Status switch
                {
                    "bekliyor" => ChargeStatus.Pending,
                    "kismi" => ChargeStatus.PartiallyPaid,
                    "tamodendi" => ChargeStatus.Paid,
                    "gecikti" => ChargeStatus.Overdue,
                    _ => (ChargeStatus?)null
                };
                if (filteredStatus.HasValue)
                    query = query.Where(charge => charge.Status == filteredStatus.Value);
            }
        }
        else
        {
            query = query.Where(charge => charge.Status != ChargeStatus.Cancelled);
        }

        if (!string.IsNullOrWhiteSpace(tableQuery.Q))
        {
            var search = tableQuery.Q.Trim();
            query = query.Where(ChargeSpaceQueries.Or(
                charge => EF.Functions.Like(charge.Tenant.Name, $"%{search}%")
                    || charge.LineItems.Any(lineItem =>
                        EF.Functions.Like(lineItem.Description, $"%{search}%")),
                ChargeSpaceQueries.AnySpace(space => EF.Functions.Like(space.Name, $"%{search}%"))));
        }

        var itemsQuery = query
            .OrderByDescending(charge => charge.CreatedAt)
            .ThenByDescending(charge => charge.Id)
            .Select(charge => new ManualChargeListItemDto
            {
                Id = charge.Id,
                ChargeNo = charge.ChargeNo,
                LeaseId = charge.LeaseId,
                LeaseNo = charge.Lease != null ? charge.Lease.LeaseNo : null,
                TenantId = charge.TenantId,
                TenantCategoryName = charge.Tenant.TenantCategory != null
                    ? charge.Tenant.TenantCategory.Name
                    : null,
                TenantDisplayName = charge.Tenant.Name,
                SpaceId = charge.SpaceId,
                SpaceName = charge.Space!.Name,
                ChargeTypeCode = charge.LineItems
                    .OrderBy(lineItem => lineItem.ChargeType.SortOrder)
                    .Select(lineItem => lineItem.ChargeType.Code)
                    .FirstOrDefault(),
                FirstLineItemDescription = charge.LineItems
                    .OrderBy(lineItem => lineItem.ChargeType.SortOrder)
                    .Select(lineItem => lineItem.Description)
                    .FirstOrDefault(),
                ExpectedAmount = charge.ExpectedAmount,
                VatAmount = charge.KdvAmount,
                TotalAmount = charge.TotalAmount,
                PaidAmount = charge.PaidAmount,
                DueDate = charge.DueDate,
                Status = charge.Status,
                CancellationNote = charge.CancellationNote
            });

        return await FillLeaseSpacesAsync(await GetPagedResultAsync(query, itemsQuery, tableQuery));
    }

    public async Task<CurrentLeaseChargeDto> GetCurrentLeaseChargeAsync(GetCurrentLeaseChargeInput input)
    {
        var charge = await _dbSet
            .AsNoTracking()
            .Where(item => item.LeaseId == input.LeaseId
                && item.Status != ChargeStatus.Cancelled
                && item.PeriodStart <= input.Today)
            .OrderByDescending(item => item.PeriodStart)
            .Select(item => new
            {
                item.Id,
                item.PeriodStart,
                item.PeriodEnd,
                Months = item.SourceType == ChargeSourceType.Lease && item.Lease != null ? (int)item.Lease.BillingPeriod : 1
            })
            .FirstOrDefaultAsync();

        return charge == null
            ? new CurrentLeaseChargeDto(null, [])
            : new CurrentLeaseChargeDto(new ChargePeriodDto(charge.PeriodStart, charge.PeriodEnd, charge.Months), await GetMonthlyFixedLineItemsAsync(charge.Id));
    }

    private Task<List<ChargeLineItemDto>> GetMonthlyFixedLineItemsAsync(int chargeId)
        => _ctx.ChargeLineItems
            .AsNoTracking()
            .Where(lineItem => lineItem.ChargeId == chargeId
                && lineItem.ChargeType.Behavior == ChargeTypeBehavior.MonthlyFixed)
            .OrderBy(lineItem => lineItem.ChargeType.SortOrder)
            .Select(lineItem => new ChargeLineItemDto
            {
                Id = lineItem.Id,
                ChargeTypeId = lineItem.ChargeTypeId,
                ChargeTypeCode = lineItem.ChargeType.Code,
                ChargeTypeSortOrder = lineItem.ChargeType.SortOrder,
                ChargeTypeName = lineItem.ChargeType.Name,
                Description = lineItem.Description,
                CalculationMethod = lineItem.CalculationMethod,
                UnitValue = lineItem.UnitValue,
                Multiplier = lineItem.Multiplier,
                Amount = lineItem.Amount,
                KdvRate = lineItem.KdvRate,
                VatAmount = lineItem.KdvAmount,
                TotalAmount = lineItem.TotalAmount,
                PaidAmount = lineItem.PaidAmount,
                PendingAmount = lineItem.Allocations
                    .Where(allocation => allocation.Status == PaymentStatus.PendingApproval)
                    .Sum(allocation => (decimal?)allocation.Amount) ?? 0m,
                SourceType = lineItem.SourceType,
                Details = lineItem.Details
                    .OrderBy(detail => detail.LeaseAreaId)
                    .Select(detail => new ChargeLineItemDetailDto
                    {
                        Id = detail.Id,
                        LeaseAreaId = detail.LeaseAreaId,
                        SpaceName = detail.LeaseArea.SnapshotName,
                        SpacePath = detail.LeaseArea.SnapshotPath,
                        CalculationMethod = detail.CalculationMethod,
                        UnitValue = detail.UnitValue,
                        Multiplier = detail.Multiplier,
                        KdvRate = detail.KdvRate,
                        Amount = detail.Amount,
                        VatAmount = detail.KdvAmount
                    }).ToList()
            })
            .ToListAsync();

    public async Task<TenantLeaseChargeDataDto> GetTenantLeaseDataAsync(
        GetTenantLeaseChargeDataInput input)
    {
        var charges = new List<ChargeListItemDto>();
        if (input.IncludeHistory)
        {
            charges = await _dbSet.AsNoTracking()
                .Where(charge => charge.TenantId == input.TenantId
                    && charge.LeaseId == input.LeaseId)
                .OrderByDescending(charge => charge.PeriodStart)
                .Select(charge => new ChargeListItemDto
                {
                    Id = charge.Id,
                    ChargeNo = charge.ChargeNo,
                    LeaseId = charge.LeaseId,
                    TenantId = charge.TenantId,
                    TenantDisplayName = charge.Tenant.Name,
                    SpaceId = charge.SpaceId,
                    SpaceName = charge.Space!.Name,
                    SpacePath = charge.Space!.Path,
                    PeriodStart = charge.PeriodStart,
                    PeriodEnd = charge.PeriodEnd,
                    PeriodMonths = charge.SourceType == ChargeSourceType.Lease && charge.Lease != null ? (int)charge.Lease.BillingPeriod : 1,
                    DueDate = charge.DueDate,
                    TotalAmount = charge.TotalAmount,
                    PaidAmount = charge.PaidAmount,
                    Status = charge.Status == ChargeStatus.Cancelled
                        ? ChargeStatus.Cancelled
                        : charge.PaidAmount >= charge.TotalAmount
                            ? ChargeStatus.Paid
                            : charge.DueDate < input.Today
                                ? ChargeStatus.Overdue
                                : charge.PaidAmount > 0
                                    ? ChargeStatus.PartiallyPaid
                                    : ChargeStatus.Pending,
                    SourceType = charge.SourceType,
                    PendingPaymentCount = charge.Allocations.Count(payment =>
                        payment.Status == PaymentStatus.PendingApproval),
                    PendingPaymentAmount = charge.Allocations
                        .Where(payment => payment.Status == PaymentStatus.PendingApproval)
                        .Sum(payment => (decimal?)payment.Amount) ?? 0m,
                    LineItems = charge.LineItems.Select(lineItem => new ChargeLineItemDto
                    {
                        Id = lineItem.Id,
                        ChargeTypeId = lineItem.ChargeTypeId,
                        ChargeTypeCode = lineItem.ChargeType.Code,
                        ChargeTypeSortOrder = lineItem.ChargeType.SortOrder,
                        ChargeTypeName = lineItem.ChargeType.Name,
                        Description = lineItem.Description,
                        CalculationMethod = lineItem.CalculationMethod,
                        UnitValue = lineItem.UnitValue,
                        Multiplier = lineItem.Multiplier,
                        Amount = lineItem.Amount,
                        KdvRate = lineItem.KdvRate,
                        VatAmount = lineItem.KdvAmount,
                        TotalAmount = lineItem.TotalAmount,
                        PaidAmount = lineItem.PaidAmount,
                        PendingAmount = lineItem.Allocations
                            .Where(allocation => allocation.Status == PaymentStatus.PendingApproval)
                            .Sum(allocation => (decimal?)allocation.Amount) ?? 0m,
                        SourceType = lineItem.SourceType,
                        Details = lineItem.Details
                            .OrderBy(detail => detail.LeaseAreaId)
                            .Select(detail => new ChargeLineItemDetailDto
                            {
                                Id = detail.Id,
                                LeaseAreaId = detail.LeaseAreaId,
                                SpaceName = detail.LeaseArea.SnapshotName,
                                SpacePath = detail.LeaseArea.SnapshotPath,
                                CalculationMethod = detail.CalculationMethod,
                                UnitValue = detail.UnitValue,
                                Multiplier = detail.Multiplier,
                                KdvRate = detail.KdvRate,
                                Amount = detail.Amount,
                                VatAmount = detail.KdvAmount
                            }).ToList()
                    }).ToList()
                })
                .ToListAsync();
            await FillLeaseSpacesAsync(charges);
        }

        var currentCharge = await _dbSet.AsNoTracking()
            .Where(charge => charge.TenantId == input.TenantId
                && charge.LeaseId == input.LeaseId
                && charge.SourceType == ChargeSourceType.Lease
                && charge.Status != ChargeStatus.Cancelled
                && charge.PeriodStart <= input.Today)
            .OrderByDescending(charge => charge.PeriodStart)
            .Select(charge => new
            {
                charge.Id,
                charge.PeriodStart,
                charge.PeriodEnd,
                Months = charge.Lease != null ? (int)charge.Lease.BillingPeriod : 1
            })
            .FirstOrDefaultAsync();

        return new TenantLeaseChargeDataDto(
            charges,
            currentCharge == null
                ? new CurrentLeaseChargeDto(null, [])
                : new CurrentLeaseChargeDto(
                    new ChargePeriodDto(currentCharge.PeriodStart, currentCharge.PeriodEnd, currentCharge.Months),
                    await GetMonthlyFixedLineItemsAsync(currentCharge.Id)));
    }

    public async Task<ManualLeaseChargeSummaryDto> GetManualLeaseChargeSummaryAsync(
        GetManualLeaseChargeSummaryInput input)
    {
        var remainingAmounts = await _dbSet
            .AsNoTracking()
            .Where(charge => charge.LeaseId == input.LeaseId
                && charge.SourceType == ChargeSourceType.Manual
                && charge.Status != ChargeStatus.Cancelled)
            .Select(charge => charge.TotalAmount - charge.PaidAmount)
            .ToListAsync();

        return new ManualLeaseChargeSummaryDto(
            remainingAmounts.Count,
            remainingAmounts.Sum());
    }

    public async Task<TenantPanelChargeDataDto> GetTenantPanelDataAsync(
        GetTenantPanelChargeDataInput input,
        SpaceAccessScope scope)
    {
        var openCharges = ApplyScope(
            _dbSet.AsNoTracking().Where(charge =>
                charge.TenantId == input.TenantId
                && charge.Status != ChargeStatus.Cancelled
                && charge.TotalAmount > charge.PaidAmount),
            scope);

        var totalOutstandingDebt = 0m;
        var upcomingPaymentCount = 0;
        var upcomingPaymentAmount = 0m;
        var overdueCount = 0;
        var overdueAmount = 0m;
        var debtBalanceSparkline = new List<decimal>();
        var upcomingCharges = new List<TenantPanelUpcomingChargeDataDto>();

        if (input.IncludeDebtData)
        {
            totalOutstandingDebt = await openCharges
                .SumAsync(charge => (decimal?)(charge.TotalAmount - charge.PaidAmount)) ?? 0m;
            var upcomingPayments = await openCharges
                .Where(charge => charge.DueDate >= input.Today
                    && charge.DueDate <= input.Today.AddDays(7))
                .Select(charge => new { charge.TotalAmount, charge.PaidAmount })
                .ToListAsync();
            upcomingPaymentCount = upcomingPayments.Count;
            upcomingPaymentAmount = upcomingPayments.Sum(item => item.TotalAmount - item.PaidAmount);
            var overduePayments = await openCharges
                .Where(charge => charge.DueDate < input.Today)
                .Select(charge => new { charge.TotalAmount, charge.PaidAmount })
                .ToListAsync();
            overdueCount = overduePayments.Count;
            overdueAmount = overduePayments.Sum(item => item.TotalAmount - item.PaidAmount);

            for (var monthOffset = 5; monthOffset >= 0; monthOffset--)
            {
                var monthEnd = new DateTime(input.Today.Year, input.Today.Month, 1)
                    .AddMonths(-monthOffset + 1).AddDays(-1);
                debtBalanceSparkline.Add(await openCharges
                    .Where(charge => charge.DueDate <= monthEnd)
                    .SumAsync(charge =>
                        (decimal?)(charge.TotalAmount - charge.PaidAmount)) ?? 0m);
            }

            upcomingCharges = await openCharges
                .OrderBy(charge => charge.DueDate)
                .Take(5)
                .Select(charge => new TenantPanelUpcomingChargeDataDto(
                    charge.Id,
                    charge.PeriodStart,
                    charge.DueDate,
                    charge.TotalAmount - charge.PaidAmount,
                    charge.Space != null
                        ? charge.Space.Name
                        : charge.Lease!.Areas.OrderBy(area => area.Id).Select(area => area.Space.Name).FirstOrDefault(),
                    charge.PeriodEnd,
                    charge.SourceType == ChargeSourceType.Lease && charge.Lease != null ? (int)charge.Lease.BillingPeriod : 1))
                .ToListAsync();
        }

        var monthlyExpected = new List<TenantPanelMonthlyTotalDto>();
        if (input.IncludeMonthlyExpected)
        {
            var currentMonthStart = new DateTime(input.Today.Year, input.Today.Month, 1);
            var sixMonthStart = currentMonthStart.AddMonths(-5);
            var nextMonthStart = currentMonthStart.AddMonths(1);
            var monthlyQuery = ApplyScope(
                _dbSet.AsNoTracking().Where(charge =>
                    charge.TenantId == input.TenantId
                    && charge.Status != ChargeStatus.Cancelled
                    && charge.DueDate >= sixMonthStart
                    && charge.DueDate < nextMonthStart),
                scope);
            monthlyExpected = await monthlyQuery
                .GroupBy(charge => new { charge.DueDate.Year, charge.DueDate.Month })
                .Select(group => new TenantPanelMonthlyTotalDto(
                    group.Key.Year,
                    group.Key.Month,
                    group.Sum(charge => charge.TotalAmount)))
                .ToListAsync();
        }

        return new TenantPanelChargeDataDto(
            totalOutstandingDebt,
            upcomingPaymentCount,
            upcomingPaymentAmount,
            overdueCount,
            overdueAmount,
            monthlyExpected,
            debtBalanceSparkline,
            upcomingCharges);
    }
    public async Task<Charge?> GetManualChargeByIdAsync(
        int id,
        SpaceAccessScope scope)
    {
        var query = _dbSet
            .Include(t => t.Allocations)
            .Where(t => t.Id == id && t.SourceType == ChargeSourceType.Manual);

        query = ApplyScope(query, scope);

        return await query.FirstOrDefaultAsync();
    }

    public async Task<List<Charge>> GetChargesToMarkOverdueAsync(DateTime today)
    {
        return await _dbSet.Where(t => t.Status != ChargeStatus.Paid &&
                                       t.Status != ChargeStatus.Cancelled &&
                                       t.DueDate < today)
                           .ToListAsync();
    }

    public async Task<List<Charge>> GetPendingReminderChargesAsync(
        GetPendingChargeRemindersInput input,
        CancellationToken cancellationToken)
    {
        IQueryable<Charge> query = _dbSet
            .Include(t => t.Tenant)
            .Include(t => t.Space)
            .Include(t => t.Lease!)
                .ThenInclude(lease => lease.Areas)
            .Include(t => t.Allocations)
            .Where(t => t.Status != ChargeStatus.Paid
                     && t.Status != ChargeStatus.Cancelled
                     && t.DueDate <= input.DueDateLimit);

        query = ApplyScope(query, input.Scope);

        return await query.ToListAsync(cancellationToken);
    }

    // ── Hesaplama ─────────────────────────────────────────────────────────
    public Task<Charge?> GetByReservationWithAllocationsAsync(int reservationId)
        => _dbSet.Include(charge => charge.Allocations)
            .FirstOrDefaultAsync(charge => charge.ReservationId == reservationId);

    public Task<bool> ExistsForReservationAsync(int reservationId)
        => _dbSet.AnyAsync(charge => charge.ReservationId == reservationId);

    // ── Üretim yardımcıları ───────────────────────────────────────────────
    public async Task<IReadOnlyList<RegenerationCandidate>> GetRegenerationCandidatesAsync(int leaseId, DateTime firstDay)
    {
        var rows = await _dbSet.AsNoTracking()
            .Where(t => t.LeaseId == leaseId
                     && t.PeriodStart >= firstDay
                     && t.SourceType == ChargeSourceType.Lease
                     && !t.IsReplacedByRegeneration)
            .Select(t => new
            {
                t.Id,
                t.ChargeNo,
                t.PeriodStart,
                t.Status,
                t.TotalAmount,
                t.ReplacesChargeId,
                HasAllocation = _ctx.PaymentAllocations.Any(o => o.ChargeId == t.Id),
                LineItemIds = t.LineItems.Select(i => i.Id).ToList()
            })
            .ToListAsync();
        var ids = rows.Select(r => r.Id).ToList();
        var cards = await _ctx.OnlinePaymentTransactions.AsNoTracking()
            .Where(o => ids.Contains(o.ChargeLineItem.ChargeId))
            .Select(o => new { o.ChargeLineItem.ChargeId, o.Status })
            .ToListAsync();
        var cardsByCharge = cards
            .GroupBy(c => c.ChargeId)
            .ToDictionary(g => g.Key, g => (IReadOnlyCollection<OnlinePaymentTransactionStatus>)g.Select(c => c.Status).ToList());

        return rows
            .Select(r => new RegenerationCandidate(
                r.Id,
                r.ChargeNo,
                r.PeriodStart,
                r.Status,
                r.TotalAmount,
                r.ReplacesChargeId,
                r.HasAllocation,
                cardsByCharge.GetValueOrDefault(r.Id) ?? [],
                r.LineItemIds))
            .ToList();
    }

    public Task DeleteRangeAsync(IEnumerable<Charge> entities)
    {
        _dbSet.RemoveRange(entities);
        return Task.CompletedTask;
    }

    public Task<List<string>> GetExistingChargeNosAsync()
        => _dbSet
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Select(charge => charge.ChargeNo)
            .ToListAsync();

    // Kapsam (fail-closed): sözleşmeli tahakkukta sözleşmenin tüm alanları, sözleşmesizde Charge.Space kapsam
    // köklerinden birinin altında olmalı (K32/K47). Kuralın tek ifadesi ChargeSpaceQueries.InScope.
    private static IQueryable<Charge> ApplyScope(IQueryable<Charge> query, SpaceAccessScope scope)
        => scope.HasGlobalAccess ? query : query.Where(ChargeSpaceQueries.InScope(scope));

    // Sözleşmeli tahakkukta Charge.SpaceId boştur; alan bilgisi sözleşmenin en küçük Id'li LeaseArea satırından
    // ve alan sayısı (AreaCount) ile doldurulur.
    private async Task ApplyLeaseSpacesAsync(IReadOnlyCollection<IChargeSpaceDisplay> items)
    {
        var leaseIds = items
            .Where(item => item.LeaseId != null && item.SpaceId == null)
            .Select(item => item.LeaseId!.Value)
            .Distinct()
            .ToList();
        if (leaseIds.Count == 0)
            return;

        var areas = (await _ctx.LeaseAreas.AsNoTracking()
                .Where(area => leaseIds.Contains(area.LeaseId))
                .OrderBy(area => area.Id)
                .Select(area => new { area.LeaseId, area.SpaceId, area.Space.Name, area.Space.Path })
                .ToListAsync())
            .GroupBy(area => area.LeaseId)
            .ToDictionary(group => group.Key, group => group.ToList());

        foreach (var item in items.Where(item => item.LeaseId != null && item.SpaceId == null))
        {
            if (!areas.TryGetValue(item.LeaseId!.Value, out var leaseAreas))
                continue;
            var first = leaseAreas[0];
            item.SpaceId = first.SpaceId;
            item.SpaceName = first.Name;
            item.SpacePath = first.Path;
            item.AreaCount = leaseAreas.Count;
        }
    }

    private async Task<PagedResult<T>> FillLeaseSpacesAsync<T>(PagedResult<T> page) where T : IChargeSpaceDisplay
    {
        await ApplyLeaseSpacesAsync(page.Items.Cast<IChargeSpaceDisplay>().ToList());
        return page;
    }

    private async Task<List<T>> FillLeaseSpacesAsync<T>(List<T> items) where T : IChargeSpaceDisplay
    {
        await ApplyLeaseSpacesAsync(items.Cast<IChargeSpaceDisplay>().ToList());
        return items;
    }

    private async Task<List<ChargeSpaceRefDto>> GetLeaseSpacesAsync(int leaseId)
        => await _ctx.LeaseAreas.AsNoTracking()
            .Where(area => area.LeaseId == leaseId)
            .OrderBy(area => area.Id)
            .Select(area => new ChargeSpaceRefDto(area.SpaceId, area.Space.Name, area.Space.Path))
            .ToListAsync();

    public Task<List<ChargeSpaceOptionDto>> GetManualChargeSpaceOptionsAsync(SpaceAccessScope scope)
        => LoadSpaceOptionsAsync(scope, activeOnly: true);

    public Task<List<ChargeSpaceOptionDto>> GetReportSpaceOptionsAsync(SpaceAccessScope scope)
        => LoadSpaceOptionsAsync(scope, activeOnly: false);

    private async Task<List<ChargeSpaceOptionDto>> LoadSpaceOptionsAsync(SpaceAccessScope scope, bool activeOnly)
    {
        var query = _ctx.Spaces.AsNoTracking().Where(space => !space.IsDeleted);
        if (activeOnly)
            query = query.Where(space => space.IsActive);

        if (!scope.HasGlobalAccess)
        {
            var roots = scope.RootPaths.ToList();
            query = query.Where(space => roots.Any(root => space.Path.StartsWith(root)));
        }

        var rows = await query
            .OrderBy(space => space.Path)
            .Select(space => new { space.Id, space.Name, space.Path, space.IsActive })
            .ToListAsync();

        var ancestorIds = rows
            .SelectMany(row => SpaceTreePolicy.GetAncestorIds(row.Path))
            .Distinct()
            .ToList();
        var ancestorNames = ancestorIds.Count == 0
            ? new Dictionary<int, string>()
            : await _ctx.Spaces.AsNoTracking()
                .Where(space => ancestorIds.Contains(space.Id))
                .ToDictionaryAsync(space => space.Id, space => space.Name);

        return rows
            .Select(row => new ChargeSpaceOptionDto(
                row.Id,
                row.Name,
                string.Join(" / ", SpaceTreePolicy.GetAncestorIds(row.Path)
                    .Where(ancestorNames.ContainsKey)
                    .Select(id => ancestorNames[id])
                    .Append(row.Name)),
                row.IsActive))
            .ToList();
    }
}
