using KiraTakip.Data;
using KiraTakip.Domain.Leases;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class LeaseInputRulesServiceTests : IDisposable
{
    private static readonly DateTime Start = new(2030, 1, 1);
    private static readonly DateTime End = new(2030, 12, 31);
    private static readonly DateTime TerminationDate = new(2030, 6, 30);

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly LeaseServiceTestHarness _harness;

    public LeaseInputRulesServiceTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _harness = new LeaseServiceTestHarness(_ctx);
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private static string Text(int length) => new('a', length);

    private sealed record Snapshot(
        LeaseStatus Status, DateTime End, string? Reason, DueDateRuleType Rule, int DueDay, int Logs, int Rates, int Charges);

    private async Task<Snapshot> SnapshotAsync(int leaseId)
    {
        _ctx.ChangeTracker.Clear();
        var lease = await _ctx.Leases.AsNoTracking().SingleAsync(item => item.Id == leaseId);
        return new Snapshot(
            lease.Status, lease.EndDate, lease.TerminationReason, lease.DueDateRuleType, lease.DueDay,
            await _ctx.SozlesmeIslemGecmisleri.CountAsync(log => log.LeaseId == leaseId),
            await _ctx.SozlesmeTarifeler.CountAsync(rate => rate.LeaseId == leaseId),
            await _ctx.Charges.CountAsync(charge => charge.LeaseId == leaseId));
    }

    private async Task<(LeaseServiceTestHarness.Seed Seed, Lease Lease)> ActiveLeaseAsync()
    {
        var seed = await _harness.SeedAsync(area: 50);
        var lease = await _harness.CreateDraftAsync(seed, new DateTime(2026, 1, 1), new DateTime(2026, 3, 15));
        lease.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        return (seed, lease);
    }

    private async Task AssertLeaseRejectsAsync(
        Lease lease, Func<Task> act, string code, string field)
    {
        var before = await SnapshotAsync(lease.Id);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(act);

        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
        Assert.Equal(before, await SnapshotAsync(lease.Id));
    }

    private static ExtendLeaseInput ExtendInput(
        Lease lease, decimal? rate, string? description, IReadOnlyList<LeaseRateFreezeDecision>? decisions = null)
        => new(lease.Id, new DateTime(2026, 6, 30), false, 0, rate, description, [], decisions);

    [Theory]
    [InlineData("-0.01", "Lease.InflationRateNegative")]
    [InlineData("1000", "Lease.InflationRateTooLarge")]
    [InlineData("999.991", "Lease.InflationRateTooLarge")]
    [InlineData("12.345", "Lease.InflationRatePrecision")]
    public async Task Extend_InflationRateOutOfRange_RejectedWithoutWrite(string rate, string code)
    {
        var (seed, lease) = await ActiveLeaseAsync();
        var value = decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture);

        await AssertLeaseRejectsAsync(
            lease,
            () => _harness.CreateService(seed.ReviewerId).ExtendAsync(ExtendInput(lease, value, null)),
            code, nameof(ExtendLeaseInput.InflationRate));
    }

    [Fact]
    public async Task Extend_DescriptionOverLimit_RejectedWithoutWrite()
    {
        var (seed, lease) = await ActiveLeaseAsync();

        await AssertLeaseRejectsAsync(
            lease,
            () => _harness.CreateService(seed.ReviewerId).ExtendAsync(
                ExtendInput(lease, null, Text(LeaseInputRules.ActivityDescriptionMaxLength + 1))),
            "LeaseActivityLog.DescriptionTooLong", nameof(ExtendLeaseInput.Description));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("999.99")]
    [InlineData("12.34")]
    public async Task Extend_BoundaryRateAndDescription_AcceptedAndLogged(string rate)
    {
        var (seed, lease) = await ActiveLeaseAsync();
        var value = decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture);
        var newEnd = new DateTime(2026, 6, 30);
        var decisions = await ExtensionDecisions.ForLeaseAsync(_ctx, lease.Id, newEnd, null, []);

        await _harness.CreateService(seed.ReviewerId, KiraTakip.Authorization.PermissionCatalog.Lease.OverrideRate).ExtendAsync(
            ExtendInput(lease, value, Text(LeaseInputRules.ActivityDescriptionMaxLength), decisions));

        _ctx.ChangeTracker.Clear();
        var log = await _ctx.SozlesmeIslemGecmisleri.AsNoTracking().SingleAsync(item =>
            item.LeaseId == lease.Id && item.ActivityType == LeaseActivityType.Extension);
        Assert.Equal(value, log.InflationRate);
        Assert.Equal(LeaseInputRules.ActivityDescriptionMaxLength, log.Description!.Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Terminate_ReasonMissing_RejectedWithoutWrite(string? reason)
    {
        var (seed, lease) = await ActiveLeaseAsync();

        await AssertLeaseRejectsAsync(
            lease,
            () => _harness.CreateService(seed.ReviewerId).TerminateAsync(
                new TerminateLeaseInput(lease.Id, new DateTime(2026, 2, 15), reason!, null)),
            "Lease.TerminationReasonRequired", nameof(TerminateLeaseInput.TerminationReason));
    }

    [Fact]
    public async Task Terminate_ReasonOverLimit_RejectedWithoutWrite()
    {
        var (seed, lease) = await ActiveLeaseAsync();

        await AssertLeaseRejectsAsync(
            lease,
            () => _harness.CreateService(seed.ReviewerId).TerminateAsync(new TerminateLeaseInput(
                lease.Id, new DateTime(2026, 2, 15), Text(LeaseInputRules.TerminationReasonMaxLength + 1), null)),
            "Lease.TerminationReasonTooLong", nameof(TerminateLeaseInput.TerminationReason));
    }

    [Fact]
    public async Task Terminate_DescriptionOverLimit_RejectedWithoutWrite()
    {
        var (seed, lease) = await ActiveLeaseAsync();

        await AssertLeaseRejectsAsync(
            lease,
            () => _harness.CreateService(seed.ReviewerId).TerminateAsync(new TerminateLeaseInput(
                lease.Id, new DateTime(2026, 2, 15), "Kiracı talebi",
                Text(LeaseInputRules.ActivityDescriptionMaxLength + 1))),
            "LeaseActivityLog.DescriptionTooLong", nameof(TerminateLeaseInput.Description));
    }

    [Fact]
    public async Task Terminate_BoundaryReasonUsedAsLogDescription()
    {
        var (seed, lease) = await ActiveLeaseAsync();
        var reason = Text(LeaseInputRules.TerminationReasonMaxLength);

        await _harness.CreateService(seed.ReviewerId).TerminateAsync(
            new TerminateLeaseInput(lease.Id, new DateTime(2026, 2, 15), reason, null));

        _ctx.ChangeTracker.Clear();
        var log = await _ctx.SozlesmeIslemGecmisleri.AsNoTracking().SingleAsync(item =>
            item.LeaseId == lease.Id && item.ActivityType == LeaseActivityType.Termination);
        Assert.Equal(reason, log.Description);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task UpdateDueDate_UndefinedRuleType_RejectedWithoutWrite(int ruleType)
    {
        var (seed, lease) = await ActiveLeaseAsync();

        await AssertLeaseRejectsAsync(
            lease,
            () => _harness.CreateService(seed.ReviewerId).UpdateDueDateAsync(
                new UpdateLeaseDueDateInput(lease.Id, (DueDateRuleType)ruleType, 5, null)),
            "Lease.InvalidDueDateRuleType", nameof(UpdateLeaseDueDateInput.RuleType));
    }

    [Fact]
    public async Task UpdateDueDate_DescriptionOverLimit_RejectedWithoutWrite()
    {
        var (seed, lease) = await ActiveLeaseAsync();

        await AssertLeaseRejectsAsync(
            lease,
            () => _harness.CreateService(seed.ReviewerId).UpdateDueDateAsync(new UpdateLeaseDueDateInput(
                lease.Id, DueDateRuleType.PeriodStartOffset, 5,
                Text(LeaseInputRules.ActivityDescriptionMaxLength + 1))),
            "LeaseActivityLog.DescriptionTooLong", nameof(UpdateLeaseDueDateInput.Description));
    }

    [Fact]
    public async Task UpdateDueDate_BoundaryDescription_Accepted()
    {
        var (seed, lease) = await ActiveLeaseAsync();

        await _harness.CreateService(seed.ReviewerId).UpdateDueDateAsync(new UpdateLeaseDueDateInput(
            lease.Id, DueDateRuleType.PeriodStartOffset, 5, Text(LeaseInputRules.ActivityDescriptionMaxLength)));

        Assert.Equal(DueDateRuleType.PeriodStartOffset, (await SnapshotAsync(lease.Id)).Rule);
    }

    [Fact]
    public async Task Regenerate_DefaultStartDate_RejectedWithoutWrite()
    {
        var (seed, lease) = await ActiveLeaseAsync();

        await AssertLeaseRejectsAsync(
            lease,
            () => _harness.CreateService(seed.ReviewerId).RegenerateAsync(
                new RegenerateLeaseInput(lease.Id, default, [], [], "imza")),
            "Lease.RegenerationStartDateRequired", nameof(RegenerateLeaseInput.StartDate));
    }

    private async Task<int> LeaseCountAsync() => await _ctx.Leases.IgnoreQueryFilters().CountAsync();

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task CreateDraft_UndefinedRuleType_RejectedWithoutWrite(int ruleType)
    {
        var seed = await _harness.SeedAsync();
        var before = await LeaseCountAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            _harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
                [seed.SpaceId], seed.TenantId, Start, End, (DueDateRuleType)ruleType, 10, null,
                _harness.Rates(seed))));

        Assert.Equal("Lease.InvalidDueDateRuleType", exception.Code);
        Assert.Equal(nameof(CreateLeaseDraftInput.DueDateRuleType), exception.Field);
        Assert.Equal(before, await LeaseCountAsync());
    }

    [Theory]
    [InlineData("", "Lease.InvalidActor")]
    [InlineData("missing-user", "Lease.ActorNotFound")]
    public async Task CreateDraft_ActorComesFromSession_UnknownOrMissingRejectedWithoutWrite(string sessionUserId, string code)
    {
        var seed = await _harness.SeedAsync();
        var before = await LeaseCountAsync();

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            _harness.CreateService(sessionUserId).CreateDraftAsync(new CreateLeaseDraftInput(
                [seed.SpaceId], seed.TenantId, Start, End, DueDateRuleType.FixedDayOfMonth, 10, null,
                _harness.Rates(seed))));

        Assert.Equal(code, exception.Code);
        Assert.Equal(before, await LeaseCountAsync());
    }

    [Theory]
    [InlineData("", "Lease.InvalidActor")]
    [InlineData("missing-user", "Lease.ActorNotFound")]
    public async Task GroupOperations_ActorComesFromSession_UnknownOrMissingRejectedWithoutWrite(
        string sessionUserId, string code)
    {
        var (seed, tenantB) = await SharedSeedAsync();
        var group = await ActiveGroupAsync(seed, tenantB);
        var version = await VersionAsync(group.Id);
        var before = await GroupStateAsync(group.Id);
        var service = _harness.CreateGroupService(sessionUserId);
        var members = Members(seed, tenantB);
        var updateMembers = (await _ctx.Leases.AsNoTracking()
            .Where(lease => lease.LeaseGroupId == group.Id).OrderBy(lease => lease.Id).ToListAsync())
            .Select(lease => new LeaseGroupMemberInput(lease.Id, lease.TenantId, 30, _harness.Rates(seed))).ToList();
        var operations = new Func<Task>[]
        {
            () => service.CreateGroupAsync(new CreateLeaseGroupInput(
                seed.SpaceId, Start, End, DueDateRuleType.FixedDayOfMonth, 10, "Grup", false, members)),
            () => service.UpdateGroupAsync(new UpdateLeaseGroupInput(
                group.Id, version, Start, End, DueDateRuleType.FixedDayOfMonth, 10, "Grup", false, updateMembers)),
            () => service.ResubmitGroupAsync(new ResubmitLeaseGroupInput(group.Id, version, null)),
            () => service.DeleteGroupDraftAsync(new DeleteLeaseGroupDraftInput(group.Id, version, "Silinsin")),
            () => service.ApproveGroupAsync(new ApproveLeaseGroupInput(group.Id, version, null)),
            () => service.ExtendGroupAsync(new ExtendLeaseGroupInput(
                group.Id, version, End.AddYears(1), false, 0, null, null, [])),
            () => service.TerminateGroupAsync(new TerminateLeaseGroupInput(
                group.Id, version, TerminationDate, "Test fesih", null)),
            () => service.RestructureGroupAsync(new RestructureLeaseGroupInput(
                group.Id, version, TerminationDate, "Test", null,
                TerminationDate.AddDays(1), new DateTime(2031, 6, 30), DueDateRuleType.FixedDayOfMonth, 10, "Yeni",
                false, members))
        };

        var groups = await _ctx.LeaseGroups.CountAsync();
        foreach (var operation in operations)
        {
            var exception = await Assert.ThrowsAnyAsync<BusinessException>(operation);
            Assert.Equal(code, exception.Code);
        }

        Assert.Equal(before, await GroupStateAsync(group.Id));
        Assert.Equal(groups, await _ctx.LeaseGroups.CountAsync());
    }

    [Fact]
    public async Task CreateDraft_RecordsSessionUserAsReviewActor()
    {
        var seed = await _harness.SeedAsync();

        var leaseId = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            [seed.SpaceId], seed.TenantId, Start, End, DueDateRuleType.FixedDayOfMonth, 10, null,
            _harness.Rates(seed)));

        var history = await _ctx.SozlesmeIncelemeGecmisleri.AsNoTracking()
            .SingleAsync(item => item.LeaseId == leaseId && item.ActionType == LeaseReviewActionType.DraftCreated);
        Assert.Equal(seed.ApplicantId, history.ActorUserId);
    }

    private static List<LeaseRateOverrideInput> DuplicateRates(LeaseServiceTestHarness.Seed seed)
        =>
        [
            new(seed.RentChargeTypeId, 1000, CalculationMethod.Fixed, 20),
            new(seed.RentChargeTypeId, 1200, CalculationMethod.Fixed, 20)
        ];

    [Fact]
    public async Task CreateDraft_DuplicateChargeType_RejectedWithoutWrite()
    {
        var seed = await _harness.SeedAsync();
        var before = await LeaseCountAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            _harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
                [seed.SpaceId], seed.TenantId, Start, End, DueDateRuleType.FixedDayOfMonth, 10, null,
                DuplicateRates(seed))));

        Assert.Equal("Lease.DuplicateChargeType", exception.Code);
        Assert.Equal("LeaseLineItems", exception.Field);
        Assert.Equal(before, await LeaseCountAsync());
    }

    [Fact]
    public async Task UpdateDraft_DuplicateChargeType_RejectedAndRatesUnchanged()
    {
        var seed = await _harness.SeedAsync();
        var lease = await _harness.CreateDraftAsync(seed, Start, End);
        var before = await SnapshotAsync(lease.Id);
        var rowVersion = await _ctx.Leases.AsNoTracking()
            .Where(item => item.Id == lease.Id).Select(item => item.RowVersion).SingleAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            _harness.CreateService(seed.ApplicantId).UpdateDraftAsync(new UpdateLeaseDraftInput(
                lease.Id, [seed.SpaceId], seed.TenantId, Start, End, DueDateRuleType.FixedDayOfMonth, 10, null,
                DuplicateRates(seed), rowVersion)));

        Assert.Equal("Lease.DuplicateChargeType", exception.Code);
        Assert.Equal("LeaseLineItems", exception.Field);
        Assert.Equal(before, await SnapshotAsync(lease.Id));
    }

    [Fact]
    public async Task UpdateDraft_UndefinedRuleType_RejectedAndLeaseUnchanged()
    {
        var seed = await _harness.SeedAsync();
        var lease = await _harness.CreateDraftAsync(seed, Start, End);
        var before = await SnapshotAsync(lease.Id);
        var rowVersion = await _ctx.Leases.AsNoTracking()
            .Where(item => item.Id == lease.Id).Select(item => item.RowVersion).SingleAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            _harness.CreateService(seed.ApplicantId).UpdateDraftAsync(new UpdateLeaseDraftInput(
                lease.Id, [seed.SpaceId], seed.TenantId, Start, End, (DueDateRuleType)9, 10, null,
                _harness.Rates(seed), rowVersion)));

        Assert.Equal("Lease.InvalidDueDateRuleType", exception.Code);
        Assert.Equal(before, await SnapshotAsync(lease.Id));
    }

    private async Task<(LeaseServiceTestHarness.Seed Seed, int TenantB)> SharedSeedAsync()
    {
        var seed = await _harness.SeedAsync(area: 60);
        return (seed, await _harness.AddTenantAsync($"b{seed.Suffix}"));
    }

    private static IReadOnlyCollection<LeaseGroupMemberInput> Members(
        LeaseServiceTestHarness.Seed seed, int tenantB, IReadOnlyCollection<LeaseRateOverrideInput>? secondRates = null)
        =>
        [
            new(null, seed.TenantId, 30, [new(seed.RentChargeTypeId, 1000, CalculationMethod.Fixed, 20)]),
            new(null, tenantB, 30, secondRates ?? [new(seed.RentChargeTypeId, 1000, CalculationMethod.Fixed, 20)])
        ];

    private Task<LeaseGroup> CreateGroupAsync(
        LeaseServiceTestHarness.Seed seed,
        IReadOnlyCollection<LeaseGroupMemberInput> members,
        DueDateRuleType ruleType = DueDateRuleType.FixedDayOfMonth)
        => _harness.CreateGroupService(seed.ApplicantId).CreateGroupAsync(new CreateLeaseGroupInput(
            seed.SpaceId, Start, End, ruleType, 10, "Grup", false, members));

    [Fact]
    public async Task CreateGroup_DuplicateChargeTypeInMember_RejectedWithoutWrite()
    {
        var (seed, tenantB) = await SharedSeedAsync();
        var groups = await _ctx.LeaseGroups.CountAsync();
        var leases = await LeaseCountAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            CreateGroupAsync(seed, Members(seed, tenantB, DuplicateRates(seed))));

        Assert.Equal("Lease.DuplicateChargeType", exception.Code);
        Assert.Equal("LeaseLineItems", exception.Field);
        Assert.Equal(groups, await _ctx.LeaseGroups.CountAsync());
        Assert.Equal(leases, await LeaseCountAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task CreateGroup_UndefinedRuleType_RejectedWithoutWrite(int ruleType)
    {
        var (seed, tenantB) = await SharedSeedAsync();
        var groups = await _ctx.LeaseGroups.CountAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            CreateGroupAsync(seed, Members(seed, tenantB), (DueDateRuleType)ruleType));

        Assert.Equal("Lease.InvalidDueDateRuleType", exception.Code);
        Assert.Equal("DueDateRuleType", exception.Field);
        Assert.Equal(groups, await _ctx.LeaseGroups.CountAsync());
    }

    [Fact]
    public async Task UpdateGroup_DuplicateChargeTypeInMember_RejectedAndMembersUnchanged()
    {
        var (seed, tenantB) = await SharedSeedAsync();
        var group = await CreateGroupAsync(seed, Members(seed, tenantB));
        await OwnByApplicantAsync(seed, group.Id);
        var version = await VersionAsync(group.Id);
        var existing = await _ctx.Leases.AsNoTracking()
            .Where(lease => lease.LeaseGroupId == group.Id).OrderBy(lease => lease.Id).ToListAsync();
        var rates = await _ctx.SozlesmeTarifeler.CountAsync(rate => existing.Select(l => l.Id).Contains(rate.LeaseId));

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            _harness.CreateGroupService(seed.ApplicantId).UpdateGroupAsync(new UpdateLeaseGroupInput(
                group.Id, version, Start, End, DueDateRuleType.FixedDayOfMonth, 10, "Grup", false,
                [
                    new(existing[0].Id, existing[0].TenantId, 30, DuplicateRates(seed)),
                    new(existing[1].Id, existing[1].TenantId, 30, [new(seed.RentChargeTypeId, 1000, CalculationMethod.Fixed, 20)])
                ])));

        Assert.Equal("Lease.DuplicateChargeType", exception.Code);
        _ctx.ChangeTracker.Clear();
        Assert.Equal(rates, await _ctx.SozlesmeTarifeler.CountAsync(rate => existing.Select(l => l.Id).Contains(rate.LeaseId)));
    }

    private async Task OwnByApplicantAsync(LeaseServiceTestHarness.Seed seed, int groupId)
    {
        _ctx.ChangeTracker.Clear();
        var group = await _ctx.LeaseGroups.SingleAsync(item => item.Id == groupId);
        group.CreatedBy = seed.ApplicantId;
        await _ctx.SaveChangesAsync();
        _ctx.ChangeTracker.Clear();
    }

    private async Task<byte[]> VersionAsync(int groupId)
        => await _ctx.LeaseGroups.AsNoTracking()
            .Where(group => group.Id == groupId).Select(group => group.RowVersion).SingleAsync();

    private async Task<LeaseGroup> ActiveGroupAsync(LeaseServiceTestHarness.Seed seed, int tenantB)
    {
        var group = await CreateGroupAsync(seed, Members(seed, tenantB));
        _ctx.ChangeTracker.Clear();
        var leaseIds = await _ctx.Leases.AsNoTracking()
            .Where(lease => lease.LeaseGroupId == group.Id).Select(lease => lease.Id).ToListAsync();
        foreach (var leaseId in leaseIds) await _harness.AddAllRequiredDocumentsAsync(leaseId);
        await _harness.CreateGroupService(seed.ReviewerId).ApproveGroupAsync(new ApproveLeaseGroupInput(
            group.Id, await VersionAsync(group.Id), null,
            await ApprovalDecisions.ForGroupAsync(_ctx, group.Id)));
        _ctx.ChangeTracker.Clear();
        return group;
    }

    private async Task<(string Statuses, int Logs, int Groups)> GroupStateAsync(int groupId)
    {
        _ctx.ChangeTracker.Clear();
        var leases = await _ctx.Leases.AsNoTracking()
            .Where(lease => lease.LeaseGroupId == groupId).OrderBy(lease => lease.Id).ToListAsync();
        var ids = leases.Select(lease => lease.Id).ToList();
        return (
            string.Join(',', leases.Select(lease => lease.Status)),
            await _ctx.SozlesmeIslemGecmisleri.CountAsync(log => ids.Contains(log.LeaseId)),
            await _ctx.LeaseGroups.CountAsync());
    }

    private async Task AssertGroupRejectsAsync(
        LeaseServiceTestHarness.Seed seed, int tenantB, Func<LeaseGroup, byte[], Task> act, string code, string field)
    {
        var group = await ActiveGroupAsync(seed, tenantB);
        var version = await VersionAsync(group.Id);
        var before = await GroupStateAsync(group.Id);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => act(group, version));

        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
        Assert.Equal(before, await GroupStateAsync(group.Id));
    }

    [Theory]
    [InlineData("-0.01", "Lease.InflationRateNegative")]
    [InlineData("12.345", "Lease.InflationRatePrecision")]
    [InlineData("1000", "Lease.InflationRateTooLarge")]
    public async Task ExtendGroup_InflationRateOutOfRange_RejectedWithoutWrite(string rate, string code)
    {
        var (seed, tenantB) = await SharedSeedAsync();
        var value = decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture);

        await AssertGroupRejectsAsync(
            seed, tenantB,
            (group, version) => _harness.CreateGroupService(seed.ReviewerId).ExtendGroupAsync(
                new ExtendLeaseGroupInput(group.Id, version, End.AddYears(1), false, 0, value, null, [])),
            code, nameof(ExtendLeaseGroupInput.InflationRate));
    }

    [Fact]
    public async Task ExtendGroup_DescriptionOverLimit_RejectedWithoutWrite()
    {
        var (seed, tenantB) = await SharedSeedAsync();

        await AssertGroupRejectsAsync(
            seed, tenantB,
            (group, version) => _harness.CreateGroupService(seed.ReviewerId).ExtendGroupAsync(
                new ExtendLeaseGroupInput(
                    group.Id, version, End.AddYears(1), false, 0, null,
                    Text(LeaseInputRules.ActivityDescriptionMaxLength + 1), [])),
            "LeaseActivityLog.DescriptionTooLong", nameof(ExtendLeaseGroupInput.Description));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task TerminateGroup_ReasonMissing_RejectedWithoutWrite(string? reason)
    {
        var (seed, tenantB) = await SharedSeedAsync();

        await AssertGroupRejectsAsync(
            seed, tenantB,
            (group, version) => _harness.CreateGroupService(seed.ReviewerId).TerminateGroupAsync(
                new TerminateLeaseGroupInput(group.Id, version, TerminationDate, reason!, null)),
            "LeaseGroup.TerminationReasonRequired", nameof(TerminateLeaseGroupInput.TerminationReason));
    }

    [Fact]
    public async Task TerminateGroup_ReasonOverLimit_RejectedWithoutWrite()
    {
        var (seed, tenantB) = await SharedSeedAsync();

        await AssertGroupRejectsAsync(
            seed, tenantB,
            (group, version) => _harness.CreateGroupService(seed.ReviewerId).TerminateGroupAsync(
                new TerminateLeaseGroupInput(
                    group.Id, version, TerminationDate,
                    Text(LeaseInputRules.TerminationReasonMaxLength + 1), null)),
            "Lease.TerminationReasonTooLong", nameof(TerminateLeaseGroupInput.TerminationReason));
    }

    [Fact]
    public async Task TerminateGroup_DescriptionOverLimit_RejectedWithoutWrite()
    {
        var (seed, tenantB) = await SharedSeedAsync();

        await AssertGroupRejectsAsync(
            seed, tenantB,
            (group, version) => _harness.CreateGroupService(seed.ReviewerId).TerminateGroupAsync(
                new TerminateLeaseGroupInput(
                    group.Id, version, TerminationDate, "Kiracı talebi",
                    Text(LeaseInputRules.ActivityDescriptionMaxLength + 1))),
            "LeaseActivityLog.DescriptionTooLong", nameof(TerminateLeaseGroupInput.Description));
    }

    private Task<RestructureLeaseGroupResult> RestructureAsync(
        LeaseServiceTestHarness.Seed seed, int tenantB, LeaseGroup group, byte[] version,
        string reason, string? terminationDescription)
        => _harness.CreateGroupService(seed.ReviewerId).RestructureGroupAsync(new RestructureLeaseGroupInput(
            group.Id, version, TerminationDate, reason, terminationDescription,
            TerminationDate.AddDays(1), new DateTime(2031, 6, 30), DueDateRuleType.FixedDayOfMonth, 10, "Yeni",
            false, Members(seed, tenantB)));

    [Fact]
    public async Task RestructureGroup_ReasonMissing_RejectedWithoutWrite()
    {
        var (seed, tenantB) = await SharedSeedAsync();

        await AssertGroupRejectsAsync(
            seed, tenantB,
            (group, version) => RestructureAsync(seed, tenantB, group, version, " ", null),
            "LeaseGroup.TerminationReasonRequired", nameof(RestructureLeaseGroupInput.TerminationReason));
    }

    [Fact]
    public async Task RestructureGroup_TerminationDescriptionOverLimit_RejectedWithoutWrite()
    {
        var (seed, tenantB) = await SharedSeedAsync();

        await AssertGroupRejectsAsync(
            seed, tenantB,
            (group, version) => RestructureAsync(
                seed, tenantB, group, version, "Yeniden yapılanma",
                Text(LeaseInputRules.ActivityDescriptionMaxLength + 1)),
            "LeaseActivityLog.DescriptionTooLong", nameof(RestructureLeaseGroupInput.TerminationDescription));
    }
}
