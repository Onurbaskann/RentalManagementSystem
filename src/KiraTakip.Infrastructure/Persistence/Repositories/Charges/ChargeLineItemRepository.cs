using System.Linq.Expressions;
using KiraTakip.Data;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Common;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Charges;
using Microsoft.EntityFrameworkCore;
using KiraTakip.Models.Dtos.TenantPanel;
using KiraTakip.Models.Dtos.Payment;

namespace KiraTakip.Repositories.Charges;

public class ChargeLineItemRepository(ApplicationDbContext context)
    : RepositoryBase<ChargeLineItem>(context), IChargeLineItemRepository
{
    public async Task<Dictionary<int, decimal?>> GetDepositAmountsByLeaseIdsAsync(
        IEnumerable<int> leaseIds,
        int? tenantId = null)
    {
        var ids = leaseIds.ToList();
        if (ids.Count == 0) return new Dictionary<int, decimal?>();

        var query = _dbSet
            .AsNoTracking()
            .Where(lineItem => lineItem.Charge.LeaseId.HasValue
                && ids.Contains(lineItem.Charge.LeaseId.Value)
                && lineItem.ChargeType.Code == BorcTipiConsts.Depozito
                && lineItem.Charge.Status != ChargeStatus.Cancelled);

        if (tenantId.HasValue)
            query = query.Where(lineItem => lineItem.Charge.TenantId == tenantId.Value);

        var lineItems = await query
            .Select(lineItem => new
            {
                LeaseId = lineItem.Charge.LeaseId!.Value,
                Period = lineItem.Charge.PeriodStart,
                lineItem.TotalAmount
            })
            .ToListAsync();

        return lineItems
            .GroupBy(item => item.LeaseId)
            .ToDictionary(group => group.Key, group => (decimal?)group.OrderBy(item => item.Period).First().TotalAmount);
    }

    public async Task<List<TenantPanelDebtSliceDto>> GetTenantDebtDistributionAsync(
        int tenantId,
        SpaceAccessScope scope)
    {
        var query = _dbSet.AsNoTracking()
            .Where(lineItem => lineItem.Charge.TenantId == tenantId
                && lineItem.Charge.Status != ChargeStatus.Cancelled
                && lineItem.Charge.TotalAmount > lineItem.Charge.PaidAmount
                && lineItem.Charge.TotalAmount > 0);
        if (!scope.HasGlobalAccess)
            query = query.Where(ChargeSpaceQueries.LineItemInScope(scope));

        var amounts = await query.Select(lineItem => new
        {
            Name = lineItem.ChargeType.Name,
            Amount = lineItem.TotalAmount
        }).ToListAsync();

        return amounts.GroupBy(item => item.Name)
            .Select(group => new TenantPanelDebtSliceDto(
                group.Key,
                group.Sum(item => item.Amount)))
            .OrderByDescending(item => item.Amount)
            .Take(5)
            .ToList();
    }

    public Task<ChargeLineItemPaymentBalanceDto?> GetPaymentBalanceAsync(
        int chargeLineItemId,
        CancellationToken cancellationToken = default)
        => _dbSet.AsNoTracking()
            .Where(lineItem => lineItem.Id == chargeLineItemId)
            .Select(PaymentBalanceProjection)
            .FirstOrDefaultAsync(cancellationToken);

    // Mağaza çözümü için alan (§6.9): Charge.SpaceId doluysa o; sözleşmeli tahakkukta kalemin en küçük
    // LeaseAreaId'li detayının alanı (K34: tek mağaza); detay yoksa sözleşmenin en küçük LeaseArea'sı.
    private static readonly Expression<Func<ChargeLineItem, ChargeLineItemPaymentBalanceDto>> PaymentBalanceProjection =
        lineItem => new ChargeLineItemPaymentBalanceDto(
            lineItem.Id,
            lineItem.ChargeId,
            lineItem.ChargeTypeId,
            lineItem.Charge.SpaceId
                ?? lineItem.Details.OrderBy(detail => detail.LeaseAreaId)
                    .Select(detail => (int?)detail.LeaseArea.SpaceId).FirstOrDefault()
                ?? lineItem.Charge.Lease!.Areas.OrderBy(area => area.Id)
                    .Select(area => (int?)area.SpaceId).FirstOrDefault(),
            lineItem.Charge.TenantId,
            lineItem.ChargeType.Name,
            lineItem.Description,
            lineItem.TotalAmount,
            lineItem.Allocations
                .Where(allocation => allocation.Status == PaymentStatus.Approved)
                .Sum(allocation => (decimal?)allocation.Amount) ?? 0m,
            lineItem.Allocations
                .Where(allocation => allocation.Status == PaymentStatus.PendingApproval)
                .Sum(allocation => (decimal?)allocation.Amount) ?? 0m);

    public Task<List<ChargeLineItemPaymentBalanceDto>> GetPaymentBalancesByChargeAsync(
        int chargeId,
        CancellationToken cancellationToken = default)
        => _dbSet.AsNoTracking()
            .Where(lineItem => lineItem.ChargeId == chargeId)
            .OrderBy(lineItem => lineItem.ChargeType.SortOrder)
            .ThenBy(lineItem => lineItem.Id)
            .Select(PaymentBalanceProjection)
            .ToListAsync(cancellationToken);

    public Task<ChargeLineItem?> GetForPaymentUpdateAsync(int chargeLineItemId)
        => _dbSet.FirstOrDefaultAsync(lineItem => lineItem.Id == chargeLineItemId);

    public async Task<decimal> GetChargePaidAmountTotalAsync(int chargeId)
        => await _dbSet.AsNoTracking()
            .Where(lineItem => lineItem.ChargeId == chargeId)
            .SumAsync(lineItem => (decimal?)lineItem.PaidAmount) ?? 0m;

    public Task<bool> IsChargeCancelledAsync(int chargeLineItemId, CancellationToken cancellationToken = default)
        => _dbSet.AsNoTracking()
            .AnyAsync(lineItem => lineItem.Id == chargeLineItemId
                && lineItem.Charge.Status == ChargeStatus.Cancelled, cancellationToken);

    public Task AcquirePaymentLockAsync(int chargeLineItemId)
    {
        if (_ctx.Database.CurrentTransaction == null)
            throw new InvalidOperationException("Tahakkuk kalemi ödeme kilidi aktif transaction gerektirir.");

        var resource = $"KiraTakip.Payment.ChargeLineItem.{chargeLineItemId}";
        return _ctx.Database.ExecuteSqlInterpolatedAsync($@"
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock
                @Resource = {resource},
                @LockMode = 'Exclusive',
                @LockOwner = 'Transaction',
                @LockTimeout = 10000;
            IF @result < 0
                THROW 51000, 'Tahakkuk kalemi ödeme kilidi alınamadı.', 1;");
    }
}
