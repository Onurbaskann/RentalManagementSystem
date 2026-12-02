using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Leases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class LeaseGroupConcurrencyTests : IDisposable
{
    private static readonly DateTime Start = new(2030, 1, 1);
    private static readonly DateTime End = new(2030, 12, 31);
    private static readonly DateTime TerminationDate = new(2030, 6, 30);

    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly LeaseServiceTestHarness _harness;

    public LeaseGroupConcurrencyTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
        _harness = new LeaseServiceTestHarness(_context);
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    [Fact]
    public async Task UpdateGroup_ShouldRejectStaleVersion()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateGroupAsync(seed, tenantB);
        var stale = await BumpAsync(group.Id);
        var input = await UpdateInputAsync(seed, group.Id, stale, End.AddDays(-1), 1200);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateGroupService(seed.ApplicantId).UpdateGroupAsync(input));
        _context.ChangeTracker.Clear();

        Assert.Equal(LeaseErrorCodes.GroupConcurrencyConflict, exception.Code);
        Assert.All(await LoadLeasesAsync(group.Id), lease => Assert.Equal(End, lease.EndDate));
    }

    [Fact]
    public async Task ResubmitGroup_ShouldRejectStaleVersion()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateGroupAsync(seed, tenantB);
        var stale = await BumpAsync(group.Id);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateGroupService(seed.ApplicantId).ResubmitGroupAsync(
                new ResubmitLeaseGroupInput(group.Id, stale, "Düzeltildi", seed.ApplicantId)));
        _context.ChangeTracker.Clear();

        Assert.Equal(LeaseErrorCodes.GroupConcurrencyConflict, exception.Code);
        Assert.All(await LoadLeasesAsync(group.Id), lease => Assert.Equal(LeaseStatus.Draft, lease.Status));
    }

    [Fact]
    public async Task DeleteGroupDraft_ShouldRejectStaleVersion()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateGroupAsync(seed, tenantB);
        var stale = await BumpAsync(group.Id);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateGroupService(seed.ApplicantId).DeleteGroupDraftAsync(
                new DeleteLeaseGroupDraftInput(group.Id, stale, "Vazgeçildi", seed.ApplicantId)));
        _context.ChangeTracker.Clear();

        Assert.Equal(LeaseErrorCodes.GroupConcurrencyConflict, exception.Code);
        Assert.Equal(2, (await LoadLeasesAsync(group.Id)).Count);
        Assert.True(await _context.LeaseGroups.AnyAsync(item => item.Id == group.Id));
    }

    [Fact]
    public async Task ApproveGroup_ShouldRejectStaleVersion()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateGroupAsync(seed, tenantB);
        await AddDocumentsAsync(group.Id);
        var stale = await BumpAsync(group.Id);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateGroupService(seed.ReviewerId).ApproveGroupAsync(
                new ApproveLeaseGroupInput(group.Id, stale, null, seed.ReviewerId)));
        _context.ChangeTracker.Clear();

        Assert.Equal(LeaseErrorCodes.GroupConcurrencyConflict, exception.Code);
        Assert.All(await LoadLeasesAsync(group.Id), lease => Assert.Equal(LeaseStatus.Draft, lease.Status));
    }

    [Fact]
    public async Task ExtendGroup_ShouldRejectStaleVersion()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateActiveGroupAsync(seed, tenantB);
        var stale = await BumpAsync(group.Id);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateGroupService(seed.ReviewerId).ExtendGroupAsync(
                new ExtendLeaseGroupInput(
                    group.Id, stale, End.AddYears(1), false, 0, null, null, false, [],
                    seed.ReviewerId)));
        _context.ChangeTracker.Clear();

        Assert.Equal(LeaseErrorCodes.GroupConcurrencyConflict, exception.Code);
        Assert.All(await LoadLeasesAsync(group.Id), lease => Assert.Equal(End, lease.EndDate));
    }

    [Fact]
    public async Task TerminateGroup_ShouldRejectStaleVersion()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateActiveGroupAsync(seed, tenantB);
        var stale = await BumpAsync(group.Id);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateGroupService(seed.ReviewerId).TerminateGroupAsync(
                new TerminateLeaseGroupInput(
                    group.Id, stale, TerminationDate, "Test fesih", null, seed.ReviewerId)));
        _context.ChangeTracker.Clear();

        Assert.Equal(LeaseErrorCodes.GroupConcurrencyConflict, exception.Code);
        Assert.All(await LoadLeasesAsync(group.Id), lease => Assert.Equal(LeaseStatus.Active, lease.Status));
    }

    [Fact]
    public async Task RestructureGroup_ShouldRejectStaleVersion()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateActiveGroupAsync(seed, tenantB);
        var stale = await BumpAsync(group.Id);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateGroupService(seed.ReviewerId).RestructureGroupAsync(
                new RestructureLeaseGroupInput(
                    group.Id,
                    stale,
                    TerminationDate,
                    "Yeniden yapılanma",
                    null,
                    TerminationDate.AddDays(1),
                    new DateTime(2031, 6, 30),
                    DueDateRuleType.FixedDayOfMonth,
                    10,
                    "Yeni dağılım",
                    false,
                    [
                        new LeaseGroupMemberInput(null, seed.TenantId, 35, _harness.Rates(seed)),
                        new LeaseGroupMemberInput(null, tenantB, 25, _harness.Rates(seed))
                    ],
                    seed.ReviewerId)));
        _context.ChangeTracker.Clear();

        Assert.Equal(LeaseErrorCodes.GroupConcurrencyConflict, exception.Code);
        Assert.All(await LoadLeasesAsync(group.Id), lease => Assert.Equal(LeaseStatus.Active, lease.Status));
        Assert.False(await _context.LeaseGroups.AnyAsync(item => item.PreviousGroupId == group.Id));
    }

    [Fact]
    public async Task ApproveGroup_AfterTariffOnlyUpdate_ShouldRejectOldVersionAndAcceptCurrent()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateGroupAsync(seed, tenantB);
        var openedVersion = await VersionAsync(group.Id);
        var input = await UpdateInputAsync(seed, group.Id, openedVersion, End, 1200);

        await _harness.CreateGroupService(seed.ApplicantId).UpdateGroupAsync(input);
        _context.ChangeTracker.Clear();
        await AddDocumentsAsync(group.Id);
        var currentVersion = await VersionAsync(group.Id);
        Assert.NotEqual(openedVersion, currentVersion);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateGroupService(seed.ReviewerId).ApproveGroupAsync(
                new ApproveLeaseGroupInput(group.Id, openedVersion, null, seed.ReviewerId)));
        _context.ChangeTracker.Clear();

        Assert.Equal(LeaseErrorCodes.GroupConcurrencyConflict, exception.Code);
        Assert.All(await LoadLeasesAsync(group.Id), lease => Assert.Equal(LeaseStatus.Draft, lease.Status));

        await _harness.CreateGroupService(seed.ReviewerId).ApproveGroupAsync(
            new ApproveLeaseGroupInput(
                group.Id, currentVersion, null, seed.ReviewerId,
                await ApprovalDecisions.ForGroupAsync(_context, group.Id)));
        _context.ChangeTracker.Clear();

        Assert.All(await LoadLeasesAsync(group.Id), lease => Assert.Equal(LeaseStatus.Active, lease.Status));
    }

    [Fact]
    public async Task GroupOperations_ShouldRejectEmptyVersion()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateGroupAsync(seed, tenantB);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateGroupService(seed.ReviewerId).ApproveGroupAsync(
                new ApproveLeaseGroupInput(group.Id, [], null, seed.ReviewerId)));

        Assert.Equal(LeaseErrorCodes.GroupConcurrencyConflict, exception.Code);
    }

    [Fact]
    public async Task UpdateGroup_ShouldChangeGroupVersion()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateGroupAsync(seed, tenantB);
        var before = await VersionAsync(group.Id);
        var input = await UpdateInputAsync(seed, group.Id, before, End, 1200);

        await _harness.CreateGroupService(seed.ApplicantId).UpdateGroupAsync(input);
        _context.ChangeTracker.Clear();

        Assert.NotEqual(before, await VersionAsync(group.Id));
    }

    [Fact]
    public async Task ExtendGroup_ShouldChangeGroupVersion()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateActiveGroupAsync(seed, tenantB);
        var before = await VersionAsync(group.Id);

        await _harness.CreateGroupService(seed.ReviewerId).ExtendGroupAsync(
            new ExtendLeaseGroupInput(
                group.Id, before, End.AddYears(1), false, 0, null, null, true, [],
                seed.ReviewerId,
                await ExtensionDecisions.ForGroupAsync(_context, group.Id, End.AddYears(1))));
        _context.ChangeTracker.Clear();

        Assert.NotEqual(before, await VersionAsync(group.Id));
    }

    [Fact]
    public async Task MemberRegenerate_ShouldChangeGroupVersion_SoStaleGroupExtendIsRejected()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateActiveGroupAsync(seed, tenantB);
        var stale = await VersionAsync(group.Id);
        var member = (await LoadLeasesAsync(group.Id)).First();

        await _harness.CreateService(seed.ReviewerId).RegenerateAsync(new RegenerateLeaseInput(
            member.Id,
            Start,
            CanOverrideRate: true,
            [],
            await ExtensionDecisions.ForRegenerationAsync(_context, member.Id, Start),
            string.Empty));
        _context.ChangeTracker.Clear();
        Assert.NotEqual(stale, await VersionAsync(group.Id));

        var oldRates = new[] { new LeaseRateOverrideInput(seed.RentChargeTypeId, 100, CalculationMethod.Fixed, 20) };
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateGroupService(seed.ReviewerId).ExtendGroupAsync(
                new ExtendLeaseGroupInput(
                    group.Id, stale, End.AddYears(1), false, 0, null, null, true,
                    [new ExtendLeaseGroupMemberInput(member.Id, oldRates)],
                    seed.ReviewerId)));
        _context.ChangeTracker.Clear();

        Assert.Equal(LeaseErrorCodes.GroupConcurrencyConflict, exception.Code);
        Assert.All(await LoadLeasesAsync(group.Id), lease => Assert.Equal(End, lease.EndDate));
    }

    [Fact]
    public async Task MemberDueDateUpdate_ShouldChangeGroupVersion()
    {
        var (seed, tenantB) = await SeedAsync();
        var group = await CreateActiveGroupAsync(seed, tenantB);
        var before = await VersionAsync(group.Id);
        var member = (await LoadLeasesAsync(group.Id)).First();

        await _harness.CreateService(seed.ReviewerId).UpdateDueDateAsync(new UpdateLeaseDueDateInput(
            member.Id, DueDateRuleType.FixedDayOfMonth, 15, null));
        _context.ChangeTracker.Clear();

        Assert.NotEqual(before, await VersionAsync(group.Id));
    }

    private async Task<(LeaseServiceTestHarness.Seed Seed, int TenantB)> SeedAsync()
    {
        var seed = await _harness.SeedAsync(area: 60, isShared: true);
        return (seed, await _harness.AddTenantAsync($"b{seed.Suffix}"));
    }

    private async Task<LeaseGroup> CreateGroupAsync(LeaseServiceTestHarness.Seed seed, int tenantB)
    {
        var group = await _harness.CreateGroupService(seed.ApplicantId).CreateGroupAsync(
            new CreateLeaseGroupInput(
                seed.SpaceId,
                Start,
                End,
                DueDateRuleType.FixedDayOfMonth,
                10,
                "Paylaşımlı test",
                false,
                [
                    new LeaseGroupMemberInput(null, seed.TenantId, 30, _harness.Rates(seed)),
                    new LeaseGroupMemberInput(null, tenantB, 30, _harness.Rates(seed))
                ],
                seed.ApplicantId));
        group.CreatedBy = seed.ApplicantId;
        foreach (var lease in await _context.Leases.Where(item => item.LeaseGroupId == group.Id).ToListAsync())
            lease.CreatedBy = seed.ApplicantId;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        return group;
    }

    private async Task<LeaseGroup> CreateActiveGroupAsync(LeaseServiceTestHarness.Seed seed, int tenantB)
    {
        var group = await CreateGroupAsync(seed, tenantB);
        await AddDocumentsAsync(group.Id);
        await _harness.CreateGroupService(seed.ReviewerId).ApproveGroupAsync(
            new ApproveLeaseGroupInput(
                group.Id, await VersionAsync(group.Id), null, seed.ReviewerId,
                await ApprovalDecisions.ForGroupAsync(_context, group.Id)));
        _context.ChangeTracker.Clear();
        Assert.All(await LoadLeasesAsync(group.Id), lease => Assert.Equal(LeaseStatus.Active, lease.Status));
        return group;
    }

    // Grup satırını başka bir kullanıcı güncellemiş gibi RowVersion değiştirilir; eski sürüm döndürülür.
    private async Task<byte[]> BumpAsync(int groupId)
    {
        var old = await VersionAsync(groupId);
        await _context.LeaseGroups.Where(item => item.Id == groupId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.UpdatedAt, DateTime.UtcNow));
        _context.ChangeTracker.Clear();
        Assert.NotEqual(old, await VersionAsync(groupId));
        return old;
    }

    private async Task<UpdateLeaseGroupInput> UpdateInputAsync(
        LeaseServiceTestHarness.Seed seed, int groupId, byte[] version, DateTime endDate, decimal rent)
    {
        var leases = await LoadLeasesAsync(groupId);
        var rates = new[] { new LeaseRateOverrideInput(seed.RentChargeTypeId, rent, CalculationMethod.Fixed, 20) };
        return new UpdateLeaseGroupInput(
            groupId,
            version,
            Start,
            endDate,
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Paylaşımlı test",
            false,
            leases.Select(lease => new LeaseGroupMemberInput(lease.Id, lease.TenantId, 30, rates)).ToList(),
            seed.ApplicantId);
    }

    private async Task<byte[]> VersionAsync(int groupId)
        => await _context.LeaseGroups.AsNoTracking()
            .Where(group => group.Id == groupId)
            .Select(group => group.RowVersion)
            .SingleAsync();

    private async Task<List<Lease>> LoadLeasesAsync(int groupId)
        => await _context.Leases
            .AsNoTracking()
            .Where(lease => lease.LeaseGroupId == groupId)
            .OrderBy(lease => lease.Id)
            .ToListAsync();

    private async Task AddDocumentsAsync(int groupId)
    {
        foreach (var lease in await LoadLeasesAsync(groupId))
            await _harness.AddAllRequiredDocumentsAsync(lease.Id);
    }
}
