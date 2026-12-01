using KiraTakip.Data;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

public class LeaseApprovalModelTests
{
    [Fact]
    public void WorkflowEnums_ShouldKeepApprovedNumericValues()
    {
        Assert.Equal(1, (int)LeaseStatus.Active);
        Assert.Equal(2, (int)LeaseStatus.Ended);
        Assert.Equal(3, (int)LeaseStatus.Terminated);
        Assert.Equal(4, (int)LeaseStatus.Draft);
        Assert.Equal(5, (int)LeaseStatus.RevisionRequested);

        Assert.Equal(1, (int)LeaseReviewActionType.DraftCreated);
        Assert.Equal(2, (int)LeaseReviewActionType.DraftUpdated);
        Assert.Equal(3, (int)LeaseReviewActionType.RevisionRequested);
        Assert.Equal(4, (int)LeaseReviewActionType.Resubmitted);
        Assert.Equal(5, (int)LeaseReviewActionType.Approved);
        Assert.Equal(6, (int)LeaseReviewActionType.Deleted);
        Assert.DoesNotContain("Comment", Enum.GetNames<LeaseReviewActionType>());
    }

    [Fact]
    public void WorkflowModel_ShouldConfigureConcurrencyRelationsAndIndexes()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=ModelOnly;Trusted_Connection=True")
            .Options;
        using var context = new ApplicationDbContext(
            options,
            new DummyHttpContextAccessor(),
            new DummyCurrentUserContext(), TestBusinessClock.Create());

        var leaseType = context.Model.FindEntityType(typeof(Lease))!;
        var rowVersion = leaseType.FindProperty(nameof(Lease.RowVersion))!;
        Assert.True(rowVersion.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, rowVersion.ValueGenerated);

        Assert.DoesNotContain(leaseType.GetIndexes(), index =>
            index.GetDatabaseName() == "UX_Sozlesmeler_BirimId_AcikBasvuru");
        var leaseAreaType = context.Model.FindEntityType(typeof(LeaseArea))!;
        Assert.Contains(leaseAreaType.GetIndexes(), index =>
            index.GetDatabaseName() == "UX_SozlesmeAlanlari_SozlesmeId_AlanId_Silinmemis");

        var historyType = context.Model.FindEntityType(typeof(LeaseReviewHistory))!;
        Assert.Equal(1000, historyType.FindProperty(nameof(LeaseReviewHistory.Explanation))!.GetMaxLength());
        Assert.NotNull(historyType.GetQueryFilter());
        Assert.Contains(historyType.GetIndexes(), index =>
            index.GetDatabaseName() == "IX_SozlesmeIncelemeGecmisleri_SozlesmeId_IslemTarihi");
        Assert.Contains(historyType.GetIndexes(), index =>
            index.GetDatabaseName() == "IX_SozlesmeIncelemeGecmisleri_IslemYapanKullaniciId");

        var leaseForeignKey = historyType.GetForeignKeys().Single(foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Lease));
        var actorForeignKey = historyType.GetForeignKeys().Single(foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ApplicationUser));
        Assert.Equal(DeleteBehavior.Restrict, leaseForeignKey.DeleteBehavior);
        Assert.Equal(DeleteBehavior.Restrict, actorForeignKey.DeleteBehavior);
    }
}

[Collection("Database collection")]
public class LeaseApprovalDatabaseTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public LeaseApprovalDatabaseTests(DatabaseFixture fixture)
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
    public async Task HistoryAndRowVersion_ShouldBePersistedForSameLease()
    {
        var seed = await SeedAsync();
        var lease = CreateDraft(seed.FirstSpace, seed.TenantId);
        _context.Leases.Add(lease);
        await _context.SaveChangesAsync();

        Assert.NotEmpty(lease.RowVersion);
        var initialRowVersion = lease.RowVersion.ToArray();

        _context.SozlesmeIncelemeGecmisleri.AddRange(
            CreateHistory(lease.Id, seed.ActorUserId, LeaseReviewActionType.DraftCreated),
            CreateHistory(lease.Id, seed.ActorUserId, LeaseReviewActionType.DraftUpdated));
        lease.Description = "Güncellendi";
        await _context.SaveChangesAsync();

        Assert.False(initialRowVersion.SequenceEqual(lease.RowVersion));
        Assert.Equal(2, await _context.SozlesmeIncelemeGecmisleri.CountAsync(x => x.LeaseId == lease.Id));
    }

    [Fact]
    public async Task SecondDraftForSameSpace_ShouldBeAllowedAtDatabaseLevel()
    {
        var seed = await SeedAsync();
        _context.Leases.Add(CreateDraft(seed.FirstSpace, seed.TenantId));
        await _context.SaveChangesAsync();

        _context.Leases.Add(CreateDraft(seed.FirstSpace, seed.TenantId));
        await _context.SaveChangesAsync();

        Assert.Equal(2, await _context.LeaseAreas.CountAsync(x => x.SpaceId == seed.FirstSpace.Id));
    }

    private async Task<LeaseApprovalSeed> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), Name = $"Onay Kiracı {suffix}", TenantNo = $"ON{suffix}" };
        var actor = new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(),
            UserName = $"onay-{suffix}",
            NormalizedUserName = $"ONAY-{suffix.ToUpperInvariant()}",
            UserType = UserType.Internal
        };

        _context.AddRange(tenant, actor);
        await _context.SaveChangesAsync();

        var root = await SpaceTestSeed.AddRootAsync(_context, $"Onay Test {suffix}");
        var firstSpace = await SpaceTestSeed.AddChildAsync(_context, root, $"Alan 1 {suffix}", 10);
        var secondSpace = await SpaceTestSeed.AddChildAsync(_context, root, $"Alan 2 {suffix}", 20);

        return new LeaseApprovalSeed(firstSpace, secondSpace, tenant.Id, actor.Id);
    }

    private static Lease CreateDraft(Space space, int tenantId) => new()
    {
        LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
        TenantId = tenantId,
        Status = LeaseStatus.Draft,
        StartDate = new DateTime(2026, 9, 1),
        EndDate = new DateTime(2027, 9, 1),
        DueDay = 1,
        Areas =
        [
            new LeaseArea
            {
                SpaceId = space.Id,
                RentedArea = space.Area,
                SnapshotCode = space.Code,
                SnapshotName = space.Name,
                SnapshotPath = space.Path,
                SnapshotArea = space.Area
            }
        ]
    };

    private static LeaseReviewHistory CreateHistory(
        int leaseId,
        string actorUserId,
        LeaseReviewActionType actionType) => new()
        {
            LeaseId = leaseId,
            ActorUserId = actorUserId,
            ActionType = actionType,
            ToStatus = LeaseStatus.Draft,
            ActionDate = DateTime.UtcNow
        };

    private sealed record LeaseApprovalSeed(
        Space FirstSpace,
        Space SecondSpace,
        int TenantId,
        string ActorUserId);
}
