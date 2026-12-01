using KiraTakip.Data;
using KiraTakip.Migrations;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

/// <summary>
/// NormalizeTimesToBusinessTime: eski kodun UTC yazdığı sütunlar iş saatine çevrilir, DateTime.Now ile yazılanlar korunur.
/// Migration DB'de uygulanmış olduğundan test iş saatindeki değerlerle başlar, Down (UTC'ye) ve Up (geri) çalıştırır;
/// her şey transaction içinde, sonunda rollback edilir.
/// </summary>
[Collection("Database collection")]
public class NormalizeTimesMigrationTests : IDisposable
{
    private static readonly DateTime Business = new(2025, 6, 15, 12, 0, 0);
    private static readonly DateTime Utc = new(2025, 6, 15, 9, 0, 0);

    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public NormalizeTimesMigrationTests(DatabaseFixture fixture)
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
    public async Task DownConvertsOnlyFormerUtcColumns_AndUpRestoresThem()
    {
        var harness = new LeaseServiceTestHarness(_context);
        var seed = await harness.SeedAsync();
        var lease = await harness.CreateDraftAsync(seed, new DateTime(2030, 1, 1), new DateTime(2030, 12, 31));

        var creation = await AddActivityAsync(lease.Id, LeaseActivityType.Creation);
        var extension = await AddActivityAsync(lease.Id, LeaseActivityType.Extension);
        var review = await AddReviewAsync(lease.Id, seed.ReviewerId);
        await _context.Tenants.IgnoreQueryFilters().Where(tenant => tenant.Id == seed.TenantId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(tenant => tenant.CreatedAt, Business)
                .SetProperty(tenant => tenant.RegistrationDate, Business));

        await RunAsync(migration => migration.DownOperations);

        Assert.Equal(Utc, await ActivityDateAsync(creation));
        Assert.Equal(Business, await ActivityDateAsync(extension));
        Assert.Equal(Utc, await ActivityCreatedAtAsync(extension));
        Assert.Equal(Utc, await ReviewDateAsync(review));
        Assert.Equal((Utc, Business), await TenantDatesAsync(seed.TenantId));

        await RunAsync(migration => migration.UpOperations);

        Assert.Equal(Business, await ActivityDateAsync(creation));
        Assert.Equal(Business, await ActivityDateAsync(extension));
        Assert.Equal(Business, await ActivityCreatedAtAsync(extension));
        Assert.Equal(Business, await ReviewDateAsync(review));
        Assert.Equal((Business, Business), await TenantDatesAsync(seed.TenantId));
    }

    private async Task RunAsync(Func<Migration, IReadOnlyList<MigrationOperation>> select)
    {
        var migration = new NormalizeTimesToBusinessTime { ActiveProvider = _context.Database.ProviderName };
        foreach (var operation in select(migration).OfType<SqlOperation>())
            await _context.Database.ExecuteSqlRawAsync(operation.Sql);
    }

    private async Task<int> AddActivityAsync(int leaseId, LeaseActivityType type)
    {
        var row = new LeaseActivityLog
        {
            LeaseId = leaseId,
            ActivityType = type,
            TransactionDate = Business,
            Description = "Migration testi"
        };
        _context.SozlesmeIslemGecmisleri.Add(row);
        await _context.SaveChangesAsync();
        await _context.SozlesmeIslemGecmisleri.Where(item => item.Id == row.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.CreatedAt, Business));
        return row.Id;
    }

    private async Task<int> AddReviewAsync(int leaseId, string actorUserId)
    {
        var row = new LeaseReviewHistory
        {
            LeaseId = leaseId,
            ActionType = LeaseReviewActionType.Approved,
            ActorUserId = actorUserId,
            ActionDate = Business
        };
        _context.SozlesmeIncelemeGecmisleri.Add(row);
        await _context.SaveChangesAsync();
        return row.Id;
    }

    private Task<DateTime> ActivityDateAsync(int id)
        => _context.SozlesmeIslemGecmisleri.AsNoTracking()
            .Where(item => item.Id == id).Select(item => item.TransactionDate).SingleAsync();

    private Task<DateTime> ActivityCreatedAtAsync(int id)
        => _context.SozlesmeIslemGecmisleri.AsNoTracking()
            .Where(item => item.Id == id).Select(item => item.CreatedAt).SingleAsync();

    private Task<DateTime> ReviewDateAsync(int id)
        => _context.SozlesmeIncelemeGecmisleri.AsNoTracking()
            .Where(item => item.Id == id).Select(item => item.ActionDate).SingleAsync();

    private async Task<(DateTime CreatedAt, DateTime RegistrationDate)> TenantDatesAsync(int tenantId)
    {
        var tenant = await _context.Tenants.IgnoreQueryFilters().AsNoTracking()
            .Where(item => item.Id == tenantId)
            .Select(item => new { item.CreatedAt, item.RegistrationDate })
            .SingleAsync();
        return (tenant.CreatedAt, tenant.RegistrationDate);
    }
}
