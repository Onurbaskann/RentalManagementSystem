using KiraTakip.Data;
using KiraTakip.Infrastructure.Persistence;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Leases;
using KiraTakip.Services.Leases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class LeaseExpirationServiceTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly MutableTimeProvider _timeProvider =
        new(new DateTimeOffset(2026, 8, 13, 7, 0, 0, TimeSpan.Zero));

    public LeaseExpirationServiceTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    [Fact]
    public async Task Expire_ShouldEndOnlyActiveLeasesPastEndDate()
    {
        var seed = await SeedAsync();
        var today = _timeProvider.GetUtcNow().UtcDateTime.AddHours(3).Date;
        var expired = await AddLeaseAsync(seed, LeaseStatus.Active, today.AddDays(-1));
        var endsToday = await AddLeaseAsync(seed, LeaseStatus.Active, today);
        var terminated = await AddLeaseAsync(seed, LeaseStatus.Terminated, today.AddDays(-10));
        var draft = await AddLeaseAsync(seed, LeaseStatus.Draft, today.AddDays(-10));
        var service = CreateService();

        var candidates = await service.FindCandidatesAsync(new FindLeaseExpirationCandidatesInput(1000));
        Assert.Contains(expired.Id, candidates);
        Assert.DoesNotContain(endsToday.Id, candidates);
        Assert.DoesNotContain(terminated.Id, candidates);
        Assert.DoesNotContain(draft.Id, candidates);

        Assert.True(await service.ExpireAsync(new ExpireLeaseInput(expired.Id)));
        Assert.False(await service.ExpireAsync(new ExpireLeaseInput(expired.Id)));
        Assert.False(await service.ExpireAsync(new ExpireLeaseInput(endsToday.Id)));
        Assert.False(await service.ExpireAsync(new ExpireLeaseInput(terminated.Id)));
        Assert.False(await service.ExpireAsync(new ExpireLeaseInput(draft.Id)));

        await _context.Entry(expired).ReloadAsync();
        Assert.Equal(LeaseStatus.Ended, expired.Status);
        var log = Assert.Single(await _context.SozlesmeIslemGecmisleri
            .Where(activity => activity.LeaseId == expired.Id)
            .ToListAsync());
        Assert.Equal(LeaseActivityType.Expiration, log.ActivityType);
        Assert.Equal(LeaseStatus.Active, (await _context.Leases.FindAsync(endsToday.Id))!.Status);
        Assert.Equal(LeaseStatus.Terminated, (await _context.Leases.FindAsync(terminated.Id))!.Status);
        Assert.Equal(LeaseStatus.Draft, (await _context.Leases.FindAsync(draft.Id))!.Status);
    }

    [Fact]
    public async Task Expire_ShouldUseBusinessDayBoundaryInsteadOfUtcDay()
    {
        var seed = await SeedAsync();
        _timeProvider.Set(new DateTimeOffset(2026, 8, 13, 21, 30, 0, TimeSpan.Zero));
        var endedInBusinessTime = await AddLeaseAsync(seed, LeaseStatus.Active, new DateTime(2026, 8, 13));
        var endsBusinessToday = await AddLeaseAsync(seed, LeaseStatus.Active, new DateTime(2026, 8, 14));
        var service = CreateService();

        var candidates = await service.FindCandidatesAsync(new FindLeaseExpirationCandidatesInput(1000));

        Assert.Contains(endedInBusinessTime.Id, candidates);
        Assert.DoesNotContain(endsBusinessToday.Id, candidates);
        Assert.True(await service.ExpireAsync(new ExpireLeaseInput(endedInBusinessTime.Id)));
        Assert.False(await service.ExpireAsync(new ExpireLeaseInput(endsBusinessToday.Id)));
        var log = await _context.SozlesmeIslemGecmisleri
            .SingleAsync(activity => activity.LeaseId == endedInBusinessTime.Id);
        Assert.Equal(new DateTime(2026, 8, 13, 21, 30, 0).AddHours(3), log.TransactionDate);
    }

    private LeaseExpirationService CreateService()
        => new(
            new LeaseRepository(_context, TestBusinessClock.Create()),
            new UnitOfWork(_context),
            new EfCoreConcurrencyViolationDetector(),
            TestBusinessClock.Create(_timeProvider));

    private async Task<Lease> AddLeaseAsync(
        (int SpaceId, int TenantId) seed,
        LeaseStatus status,
        DateTime endDate)
    {
        var lease = new Lease
        {
            Areas = [new LeaseArea { SpaceId = seed.SpaceId, RentedArea = 50 }],
            TenantId = seed.TenantId,
            LeaseNo = $"LE-{Guid.NewGuid():N}"[..20],
            Status = status,
            StartDate = endDate.AddMonths(-6),
            EndDate = endDate
        };
        _context.Leases.Add(lease);
        await _context.SaveChangesAsync();
        return lease;
    }

    private async Task<(int SpaceId, int TenantId)> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"SE-{suffix}", Name = $"Sona Erme Kiracı {suffix}" };
        _context.Tenants.Add(tenant);
        await _context.SaveChangesAsync();
        var space = await SpaceTestSeed.AddRootAsync(_context, $"Sona Erme Birimi {suffix}", 50);
        return (space.Id, tenant.Id);
    }
}
