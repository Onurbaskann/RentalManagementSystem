using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Reservation;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Leases;
using KiraTakip.Services.Reservations;
using KiraTakip.Tests.Integration.Security;

namespace KiraTakip.Tests.Integration.Spaces;

[Collection("Database collection")]
public sealed class SpaceDetailTabsTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private static DateTime Today => TestBusinessClock.Create().Today;

    private async Task<ScopeMatrix> SeedAlignedAsync()
    {
        var matrix = await SeedAsync();
        foreach (var lease in matrix.Sites.Select(s => s.Lease))
        {
            lease.StartDate = Today.AddDays(-30);
            lease.EndDate = Today.AddDays(30);
        }
        foreach (var lease in new[] { matrix.TerminatedA1, matrix.TerminatedB })
        {
            lease.StartDate = Today.AddDays(-30);
            lease.EndDate = Today.AddDays(30);
            lease.TerminationDate = Today.AddDays(-10);
        }
        await Ctx.SaveChangesAsync();
        return matrix;
    }

    private LeaseService Leases(ScopeMatrix matrix, PermissionScopeContext scope)
        => new LeaseServiceTestHarness(Ctx, scope).CreateService(matrix.UserId);

    private ReservationService Reservations(PermissionScopeContext scope)
        => new(new ReservationRepository(Ctx), null!, null!, null!, null!,
            ReservationBusinessRulesTestFactory.Create(scopeReader: scope), scope, null!, null!, null!, null!, null!);

    private static TableQuery Query(int page = 1, int size = 10) => new() { Page = page, Size = size };

    private async Task<Tenant> AddTenantAsync(string label)
    {
        var uid = Guid.NewGuid().ToString("N")[..8];
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"DT{uid}", Name = $"Sekme Kiracı {label} {uid}" };
        Ctx.Tenants.Add(tenant);
        await Ctx.SaveChangesAsync();
        return tenant;
    }

    private async Task<Lease> AddLeaseAsync(Tenant tenant, params Space[] spaces)
        => await AddLeaseAsync(tenant, LeaseStatus.Active, null, spaces);

    private async Task<Lease> AddLeaseAsync(Tenant tenant, LeaseStatus status, DateTime? terminationDate, params Space[] spaces)
    {
        var lease = new Lease
        {
            LeaseNo = $"DT-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            StartDate = Today.AddDays(-30),
            EndDate = Today.AddDays(30),
            Status = status,
            TerminationDate = terminationDate,
            Areas = spaces.Select(s => new LeaseArea { SpaceId = s.Id, RentedArea = 10m, SnapshotPath = s.Path }).ToList()
        };
        Ctx.Leases.Add(lease);
        await Ctx.SaveChangesAsync();
        return lease;
    }

    [Fact]
    public async Task Leases_RootDetailCoversSubtreeAcrossAllStatuses()
    {
        var matrix = await SeedAlignedAsync();
        var service = Leases(matrix, matrix.ScopeGlobal());

        var page = await service.GetSpaceLeasesPageAsync(new GetSpaceLeasesPageInput(matrix.RootA.Id, Query()));

        ScopeAssert.Exactly(page.Items.Select(i => i.Id), matrix.A1.Lease.Id, matrix.A2.Lease.Id, matrix.TerminatedA1.Id);
        Assert.Equal(3, page.Total);
        Assert.Equal(3, await service.GetSpaceLeaseCountAsync(new GetSpaceLeaseCountInput(matrix.RootA.Id)));
        Assert.Equal(1, await service.GetSpaceLeaseCountAsync(new GetSpaceLeaseCountInput(matrix.A2.Space.Id)));
    }

    [Fact]
    public async Task Leases_PagingUsesTotalAndSkip()
    {
        var matrix = await SeedAlignedAsync();
        var service = Leases(matrix, matrix.ScopeGlobal());

        var first = await service.GetSpaceLeasesPageAsync(new GetSpaceLeasesPageInput(matrix.RootA.Id, Query(1, 2)));
        var second = await service.GetSpaceLeasesPageAsync(new GetSpaceLeasesPageInput(matrix.RootA.Id, Query(2, 2)));

        Assert.Equal(3, first.Total);
        Assert.Equal(2, first.Items.Count);
        Assert.Single(second.Items);
        Assert.Empty(first.Items.Select(i => i.Id).Intersect(second.Items.Select(i => i.Id)));
    }

    [Fact]
    public async Task Leases_OutOfScopeTargetIsForbiddenAndMissingIsNotFound()
    {
        var matrix = await SeedAlignedAsync();
        var service = Leases(matrix, matrix.ScopeA1());

        await Assert.ThrowsAnyAsync<BusinessException>(
            () => service.GetSpaceLeasesPageAsync(new GetSpaceLeasesPageInput(matrix.A2.Space.Id, Query())));
        await Assert.ThrowsAnyAsync<BusinessException>(
            () => service.GetSpaceLeaseCountAsync(new GetSpaceLeaseCountInput(matrix.RootA.Id)));
        await Assert.ThrowsAnyAsync<BusinessException>(
            () => service.GetSpaceLeasesPageAsync(new GetSpaceLeasesPageInput(int.MaxValue, Query())));
    }

    [Fact]
    public async Task Leases_MultiAreaLeaseWithOutOfScopeAreaIsHiddenAndCardShowsNoName()
    {
        var matrix = await SeedAlignedAsync();
        var tenant = await AddTenantAsync("M");
        var multi = await AddLeaseAsync(tenant, matrix.A1.Space, matrix.A2.Space);

        var narrow = Leases(matrix, matrix.ScopeA1());
        var page = await narrow.GetSpaceLeasesPageAsync(new GetSpaceLeasesPageInput(matrix.A1.Space.Id, Query()));
        var labels = await narrow.GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([matrix.A1.Space.Id]));

        Assert.DoesNotContain(multi.Id, page.Items.Select(i => i.Id));
        Assert.DoesNotContain(tenant.Name, labels.Values.Select(v => v.TenantLabel));
        Assert.False(labels.ContainsKey(matrix.A1.Space.Id));

        var wide = Leases(matrix, matrix.ScopeA());
        var widePage = await wide.GetSpaceLeasesPageAsync(new GetSpaceLeasesPageInput(matrix.A1.Space.Id, Query()));
        var item = widePage.Items.Single(i => i.Id == multi.Id);
        Assert.Equal(2, item.AreaCount);
    }

    [Fact]
    public async Task TenantLabels_SingleTenantShowsNameAndSharedSpaceShowsGroup()
    {
        var matrix = await SeedAlignedAsync();
        var service = Leases(matrix, matrix.ScopeGlobal());

        var single = await service.GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([matrix.A1.Space.Id, matrix.A2.Space.Id]));
        Assert.Equal(matrix.A1.Tenant.Name, single[matrix.A1.Space.Id].TenantLabel);
        Assert.Equal(matrix.A2.Tenant.Name, single[matrix.A2.Space.Id].TenantLabel);

        var second = await AddTenantAsync("G");
        await AddLeaseAsync(second, matrix.A1.Space);
        var shared = await service.GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([matrix.A1.Space.Id, matrix.A2.Space.Id]));
        Assert.Equal("Grup (2 kiracı)", shared[matrix.A1.Space.Id].TenantLabel);
        Assert.Equal(matrix.A2.Tenant.Name, shared[matrix.A2.Space.Id].TenantLabel);
    }


    [Fact]
    public async Task TenantLabels_UseOccupancyHoldRule_TerminatedWithFutureTerminationDateStillShowsName()
    {
        var matrix = await SeedAlignedAsync();
        var held = await AddTenantAsync("T");
        var released = await AddTenantAsync("R");
        await AddLeaseAsync(held, LeaseStatus.Terminated, Today.AddDays(5), matrix.ChildA1);
        await AddLeaseAsync(released, LeaseStatus.Terminated, Today.AddDays(-1), matrix.ChildA2);
        await AddLeaseAsync(released, LeaseStatus.Draft, null, matrix.ChildA2);
        matrix.A1.Lease.Status = LeaseStatus.Ended;
        matrix.A1.Lease.EndDate = Today.AddDays(-2);
        await Ctx.SaveChangesAsync();

        var labels = await Leases(matrix, matrix.ScopeGlobal())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([matrix.ChildA1.Id, matrix.ChildA2.Id]));

        Assert.Equal(held.Name, labels[matrix.ChildA1.Id].TenantLabel);
        Assert.Equal("Grup (2 kiracı)", labels[matrix.ChildA2.Id].TenantLabel);
    }

    [Fact]
    public async Task TenantLabels_SharedSpaceWithHiddenMultiAreaLease_ShowsNoLabelAtAll()
    {
        var matrix = await SeedAlignedAsync();
        var hidden = await AddTenantAsync("H");
        await AddLeaseAsync(hidden, matrix.ChildA1, matrix.ChildA2);

        var narrow = await Leases(matrix, matrix.ScopeA1())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([matrix.ChildA1.Id]));
        var wide = await Leases(matrix, matrix.ScopeA())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([matrix.ChildA1.Id]));

        Assert.Empty(narrow);
        Assert.Equal("Grup (2 kiracı)", wide[matrix.ChildA1.Id].TenantLabel);
    }
    private async Task<Space> AddSpaceUnderAsync(Space parent, string label)
    {
        var space = new Space
        {
            ParentId = parent.Id,
            SpaceTypeId = parent.SpaceTypeId,
            Name = $"Alt {label}",
            Code = $"S_{Guid.NewGuid():N}"[..20],
            Area = 10m,
            Depth = parent.Depth + 1
        };
        Ctx.Spaces.Add(space);
        await Ctx.SaveChangesAsync();
        space.Path = SpaceTreePolicy.BuildPath(parent.Path, space.Id);
        await Ctx.SaveChangesAsync();
        return space;
    }

    [Fact]
    public async Task TenantLabels_DescendantHeldByAncestorLease_ShowsAncestorTenant()
    {
        var matrix = await SeedAlignedAsync();
        var floorTenant = await AddTenantAsync("K");
        await AddLeaseAsync(floorTenant, matrix.RootA);
        var underFloor = await AddSpaceUnderAsync(matrix.RootA, "Dogrudan");
        var underA1 = await AddSpaceUnderAsync(matrix.ChildA1, "A1Alti");
        var deep = await AddSpaceUnderAsync(underA1, "Derin");

        var labels = await Leases(matrix, matrix.ScopeGlobal())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([underFloor.Id, underA1.Id, deep.Id, matrix.ChildA1.Id]));

        Assert.Equal(floorTenant.Name, labels[underFloor.Id].TenantLabel);
        Assert.Equal(matrix.A1.Tenant.Name, labels[underA1.Id].TenantLabel);
        Assert.Equal(matrix.A1.Tenant.Name, labels[deep.Id].TenantLabel);
        Assert.Equal(matrix.A1.Tenant.Name, labels[matrix.ChildA1.Id].TenantLabel);
    }

    [Fact]
    public async Task TenantLabels_OwnLeaseWinsOverAncestorLease()
    {
        var matrix = await SeedAlignedAsync();
        var floorTenant = await AddTenantAsync("K");
        var ownTenant = await AddTenantAsync("O");
        await AddLeaseAsync(floorTenant, matrix.RootA);
        var child = await AddSpaceUnderAsync(matrix.RootA, "Kendi");
        await AddLeaseAsync(ownTenant, child);

        var labels = await Leases(matrix, matrix.ScopeGlobal())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([child.Id]));

        Assert.Equal(ownTenant.Name, labels[child.Id].TenantLabel);
    }

    [Fact]
    public async Task TenantLabels_AncestorLeaseWithOutOfScopeArea_ShowsNoNameOnDescendant()
    {
        var matrix = await SeedAlignedAsync();
        var hidden = await AddTenantAsync("H");
        await AddLeaseAsync(hidden, matrix.ChildA1, matrix.ChildA2);
        var child = await AddSpaceUnderAsync(matrix.ChildA1, "Gizli");

        var narrow = await Leases(matrix, matrix.ScopeA1())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([child.Id]));
        var wide = await Leases(matrix, matrix.ScopeA())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([child.Id]));

        Assert.Empty(narrow);
        Assert.Equal("Grup (2 kiracı)", wide[child.Id].TenantLabel);
    }

    [Fact]
    public async Task TenantLabels_UserScopedOnlyToDescendant_OutOfScopeLeasedAncestorShowsNoName()
    {
        var matrix = await SeedAlignedAsync();
        var a3 = await AddSpaceUnderAsync(matrix.ChildA1, "A3");

        var labels = await Leases(matrix, TestScopes.For(a3.Path))
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([a3.Id]));

        Assert.Empty(labels);
    }

    [Fact]
    public async Task TenantLabels_NearestAncestorLeaseHidden_StopsThereAndIgnoresHigherVisibleLease()
    {
        var matrix = await SeedAlignedAsync();
        var visibleTenant = await AddTenantAsync("V");
        var hiddenTenant = await AddTenantAsync("H");
        await AddLeaseAsync(visibleTenant, matrix.RootA);
        var middle = await AddSpaceUnderAsync(matrix.RootA, "Orta");
        var leaf = await AddSpaceUnderAsync(middle, "Yaprak");
        await AddLeaseAsync(hiddenTenant, middle, matrix.RootB);

        var labels = await Leases(matrix, matrix.ScopeA())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([leaf.Id]));

        Assert.Empty(labels);
    }

    [Fact]
    public async Task TenantLabels_OutOfScopeSpacesAreOmitted()
    {
        var matrix = await SeedAlignedAsync();

        var labels = await Leases(matrix, matrix.ScopeA1())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([matrix.A1.Space.Id, matrix.A2.Space.Id]));

        Assert.Equal(matrix.A1.Tenant.Name, Assert.Single(labels).Value.TenantLabel);
    }

    [Fact]
    public async Task LeaseSummaries_SingleLeaseHasLeaseIdAndNoGroupId()
    {
        var matrix = await SeedAlignedAsync();

        var summaries = await Leases(matrix, matrix.ScopeGlobal())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([matrix.A1.Space.Id]));

        var summary = summaries[matrix.A1.Space.Id];
        Assert.Equal(matrix.A1.Lease.Id, summary.LeaseId);
        Assert.Null(summary.LeaseGroupId);
    }

    [Fact]
    public async Task LeaseSummaries_GroupLeaseHasGroupIdAndNoLeaseId()
    {
        var matrix = await SeedAlignedAsync();
        var group = new LeaseGroup { SpaceId = matrix.A1.Space.Id };
        Ctx.Set<LeaseGroup>().Add(group);
        await Ctx.SaveChangesAsync();
        matrix.A1.Lease.LeaseGroupId = group.Id;
        var second = await AddLeaseAsync(await AddTenantAsync("G"), matrix.A1.Space);
        second.LeaseGroupId = group.Id;
        await Ctx.SaveChangesAsync();

        var summary = (await Leases(matrix, matrix.ScopeGlobal())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([matrix.A1.Space.Id])))[matrix.A1.Space.Id];

        Assert.Null(summary.LeaseId);
        Assert.Equal(group.Id, summary.LeaseGroupId);
    }

    [Fact]
    public async Task LeaseSummaries_ConsecutiveLeasesOfSameTenantOverlappingToday_ShowNameAndNoLink()
    {
        var matrix = await SeedAlignedAsync();
        var tenant = await AddTenantAsync("A");
        var space = await AddSpaceUnderAsync(matrix.RootA, "Ardisik");
        await AddLeaseAsync(tenant, space);
        await AddLeaseAsync(tenant, space);

        var summary = (await Leases(matrix, matrix.ScopeGlobal())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([space.Id])))[space.Id];

        Assert.Equal(tenant.Name, summary.TenantLabel);
        Assert.Null(summary.LeaseId);
        Assert.Null(summary.LeaseGroupId);
    }

    [Fact]
    public async Task LeaseSummaries_ExpiringSoonOnlyWhenEveryHoldingLeaseIsExpiringSoon()
    {
        var matrix = await SeedAlignedAsync();
        var sharedSoon = await AddSpaceUnderAsync(matrix.RootA, "Ortak");
        var bothSoon = await AddSpaceUnderAsync(matrix.RootA, "Ikisi");
        var soonLease = await AddLeaseAsync(await AddTenantAsync("S"), sharedSoon);
        soonLease.EndDate = Today.AddDays(5);
        var laterLease = await AddLeaseAsync(await AddTenantAsync("L"), sharedSoon);
        laterLease.EndDate = Today.AddDays(200);
        var soonA = await AddLeaseAsync(await AddTenantAsync("X"), bothSoon);
        soonA.EndDate = Today.AddDays(5);
        var soonB = await AddLeaseAsync(await AddTenantAsync("Y"), bothSoon);
        soonB.EndDate = Today.AddDays(10);
        await Ctx.SaveChangesAsync();

        var summaries = await Leases(matrix, matrix.ScopeGlobal())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([sharedSoon.Id, bothSoon.Id]));

        Assert.False(summaries[sharedSoon.Id].IsExpiringSoon);
        Assert.True(summaries[bothSoon.Id].IsExpiringSoon);
    }

    [Fact]
    public async Task LeaseSummaries_OutOfScopeMultiAreaLease_HasNoLabelLinkOrBadge()
    {
        var matrix = await SeedAlignedAsync();
        var multi = await AddLeaseAsync(await AddTenantAsync("M"), matrix.A1.Space, matrix.A2.Space);
        multi.EndDate = Today.AddDays(5);
        await Ctx.SaveChangesAsync();

        var summaries = await Leases(matrix, matrix.ScopeA1())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([matrix.A1.Space.Id]));

        Assert.Empty(summaries);
    }

    [Fact]
    public async Task LeaseSummaries_SelectedNodeOwnSummaryIsReturned()
    {
        var matrix = await SeedAlignedAsync();
        var summaries = await Leases(matrix, matrix.ScopeGlobal())
            .GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput([matrix.A1.Space.Id]));

        Assert.True(summaries.ContainsKey(matrix.A1.Space.Id));
    }

    [Fact]
    public async Task Leases_ActiveLeaseEndingSoonIsFlaggedInHistoryRows()
    {
        var matrix = await SeedAlignedAsync();
        var soon = await AddLeaseAsync(await AddTenantAsync("D"), matrix.ChildA1);
        soon.EndDate = Today.AddDays(5);
        matrix.A2.Lease.EndDate = Today.AddDays(200);
        await Ctx.SaveChangesAsync();

        var page = await Leases(matrix, matrix.ScopeGlobal())
            .GetSpaceLeasesPageAsync(new GetSpaceLeasesPageInput(matrix.RootA.Id, Query()));

        Assert.True(page.Items.Single(i => i.Id == soon.Id).IsExpiringSoon);
        Assert.False(page.Items.Single(i => i.Id == matrix.A2.Lease.Id).IsExpiringSoon);
    }

    [Fact]
    public async Task Reservations_RootDetailCoversSubtreeAndPages()
    {
        var matrix = await SeedAlignedAsync();
        var service = Reservations(matrix.ScopeGlobal());

        var page = await service.GetSpaceReservationsPageAsync(new GetSpaceReservationsPageInput(matrix.RootA.Id, Query()));
        var first = await service.GetSpaceReservationsPageAsync(new GetSpaceReservationsPageInput(matrix.RootA.Id, Query(1, 1)));
        var second = await service.GetSpaceReservationsPageAsync(new GetSpaceReservationsPageInput(matrix.RootA.Id, Query(2, 1)));

        ScopeAssert.Exactly(page.Items.Select(i => i.Id), matrix.A1.Reservation.Id, matrix.A2.Reservation.Id);
        Assert.Equal(2, await service.GetSpaceReservationCountAsync(new GetSpaceReservationCountInput(matrix.RootA.Id)));
        Assert.Equal(2, first.Total);
        Assert.NotEqual(first.Items.Single().Id, second.Items.Single().Id);
    }

    [Fact]
    public async Task Reservations_NarrowScopeIsForbiddenOutsideAndFiltersInside()
    {
        var matrix = await SeedAlignedAsync();
        var service = Reservations(matrix.ScopeA1());

        await Assert.ThrowsAnyAsync<BusinessException>(
            () => service.GetSpaceReservationsPageAsync(new GetSpaceReservationsPageInput(matrix.A2.Space.Id, Query())));
        await Assert.ThrowsAnyAsync<BusinessException>(
            () => service.GetSpaceReservationCountAsync(new GetSpaceReservationCountInput(matrix.RootA.Id)));
        await Assert.ThrowsAnyAsync<BusinessException>(
            () => service.GetSpaceReservationsPageAsync(new GetSpaceReservationsPageInput(int.MaxValue, Query())));

        var page = await service.GetSpaceReservationsPageAsync(new GetSpaceReservationsPageInput(matrix.A1.Space.Id, Query()));
        Assert.Equal(matrix.A1.Reservation.Id, Assert.Single(page.Items).Id);
    }
}
