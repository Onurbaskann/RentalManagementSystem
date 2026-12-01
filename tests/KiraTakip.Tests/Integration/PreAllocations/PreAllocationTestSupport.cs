using KiraTakip.Data;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Tests.Integration.Spaces;
using Microsoft.EntityFrameworkCore;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.PreAllocations;

internal sealed class PreAllocationTestContext(ApplicationDbContext ctx)
{
    private readonly string _uid = NewUid();
    private int _counter;

    public SpaceTestServices Services { get; } = new(ctx);

    public string NextCode() => $"ZP{_uid}{Interlocked.Increment(ref _counter)}";

    public async Task<int> NewTypeAsync()
        => await Services.Types.CreateAsync(TypeInput(NextCode()));

    public async Task<int> NewRootAsync(int typeId)
        => (await Services.Spaces.CreateAsync(Root(typeId, NextCode()))).Id;

    public async Task<int> NewChildAsync(int parentId, int typeId)
        => (await Services.Spaces.CreateAsync(Child(parentId, typeId, NextCode()))).Id;

    public async Task<Tenant> NewTenantAsync()
    {
        var tenant = new Tenant
        {
            TenantCategory = TestTenantCategory.New(),
            Name = $"Kiraci_{_uid}_{Interlocked.Increment(ref _counter)}",
            TenantNo = $"{_uid}{_counter}"
        };
        ctx.Tenants.Add(tenant);
        await ctx.SaveChangesAsync();
        return tenant;
    }

    public async Task<Lease> NewLeaseAsync(int tenantId)
    {
        var lease = new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenantId,
            StartDate = new DateTime(2026, 12, 1),
            EndDate = new DateTime(2027, 12, 1)
        };
        ctx.Leases.Add(lease);
        await ctx.SaveChangesAsync();
        return lease;
    }

    public async Task AddLeaseAreaAsync(int spaceId, int tenantId, LeaseStatus status, int? terminationDaysFromToday = null)
    {
        var path = (await ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == spaceId)).Path;
        ctx.Leases.Add(new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenantId,
            StartDate = DateTime.Today.AddMonths(-3),
            EndDate = DateTime.Today.AddMonths(9),
            Status = status,
            TerminationDate = terminationDaysFromToday is int days ? DateTime.Today.AddDays(days) : null,
            Areas = [new LeaseArea { SpaceId = spaceId, RentedArea = 5m, SnapshotPath = path }]
        });
        await ctx.SaveChangesAsync();
    }

    public async Task AddReservationAsync(int spaceId, int tenantId, DateTime end)
    {
        var chargeType = new ChargeType
        {
            Name = $"Rez_{_uid}_{Interlocked.Increment(ref _counter)}",
            Code = $"RZ_{_uid}{_counter}",
            Behavior = ChargeTypeBehavior.ReservationSpecific
        };
        ctx.ChargeTypes.Add(chargeType);
        await ctx.SaveChangesAsync();
        var start = end.AddHours(-1);
        ctx.Reservations.Add(new Reservation
        {
            ReservationNo = $"TEST-{Guid.NewGuid():N}"[..20],
            SpaceId = spaceId,
            ChargeTypeId = chargeType.Id,
            TenantId = tenantId,
            StartDate = start,
            EndDate = end,
            TotalDurationMinutes = 60,
            Status = ReservationStatus.Confirmed
        });
        await ctx.SaveChangesAsync();
    }

    public async Task<PreAllocation> AddAsync(
        int spaceId,
        int tenantId,
        DateTime holdUntil,
        PreAllocationStatus status = PreAllocationStatus.Active,
        DateTime? start = null,
        DateTime? end = null,
        int? leaseId = null)
    {
        var item = new PreAllocation
        {
            SpaceId = spaceId,
            TenantId = tenantId,
            StartDate = start ?? new DateTime(2026, 12, 10),
            EndDate = end ?? new DateTime(2026, 12, 20),
            HoldUntil = holdUntil,
            Status = status,
            LeaseId = leaseId
        };
        ctx.PreAllocations.Add(item);
        await ctx.SaveChangesAsync();
        return item;
    }
}
