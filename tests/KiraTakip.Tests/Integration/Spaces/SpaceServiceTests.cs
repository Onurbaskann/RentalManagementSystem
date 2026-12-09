using KiraTakip.Models.Entities;
using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Tests.Integration.PreAllocations;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.Spaces;

[Collection("Database collection")]
public class SpaceServiceTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly SpaceTestServices _svc;
    private readonly string _uid = NewUid();

    public SpaceServiceTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _svc = new SpaceTestServices(_ctx);
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private async Task<int> NewTypeAsync(string suffix = "T")
        => await _svc.Types.CreateAsync(TypeInput($"ZT{_uid}{suffix}", $"Tur {_uid}{suffix}"));

    private string Code(string suffix) => $"Z{_uid}{suffix}";

    private Task<Space> LoadAsync(int id) => _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id);

    private async Task<int> AddChildAsync(int parentId, int typeId, string code, decimal area = 10m, SpaceUsage usage = SpaceUsage.Rentable)
        => (await _svc.Spaces.CreateAsync(Child(parentId, typeId, code, area, usage))).Id;

    [Fact]
    public async Task CreateAndUpdate_RejectUndefinedUsage_WithoutWriting()
    {
        var typeId = await NewTypeAsync();
        var input = Root(typeId, Code("R"));
        var rejected = await Assert.ThrowsAsync<BusinessValidationException>(
            () => _svc.Spaces.CreateAsync(input with { Usage = (SpaceUsage)99 }));
        Assert.Equal("Usage", rejected.Field);
        Assert.False(await _ctx.Spaces.AnyAsync(space => space.Code == input.Code));

        var id = (await _svc.Spaces.CreateAsync(input)).Id;
        var before = await LoadAsync(id);
        var historyCount = await _ctx.SpaceHistories.CountAsync(history => history.SpaceId == id);
        var update = await Assert.ThrowsAsync<BusinessValidationException>(
            () => _svc.Spaces.UpdateAsync(Update(before) with { Usage = (SpaceUsage)99 }));
        Assert.Equal("Space.InvalidUsage", update.Code);
        Assert.Equal(before.Usage, (await LoadAsync(id)).Usage);
        Assert.Equal(historyCount, await _ctx.SpaceHistories.CountAsync(history => history.SpaceId == id));
    }

    [Fact]
    public async Task Create_BuildsPathAndDepth_ForRootAndFourLevels()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        var a = await AddChildAsync(root, typeId, Code("A"));
        var b = await AddChildAsync(a, typeId, Code("B"));
        var c = await AddChildAsync(b, typeId, Code("C"));
        var d = await AddChildAsync(c, typeId, Code("D"));

        var rootEntity = await LoadAsync(root);
        Assert.Equal($"/{root}/", rootEntity.Path);
        Assert.Equal(0, rootEntity.Depth);
        var leaf = await LoadAsync(d);
        Assert.Equal($"/{root}/{a}/{b}/{c}/{d}/", leaf.Path);
        Assert.Equal(4, leaf.Depth);
        Assert.Equal(c, leaf.ParentId);

        var tree = await _svc.Spaces.GetTreeAsync(new GetSpaceTreeInput(root));
        Assert.Equal(d, tree.Children[0].Children[0].Children[0].Children[0].Id);
        Assert.True(await _ctx.SpaceAddresses.AnyAsync(x => x.SpaceId == root));
    }

    [Fact]
    public async Task UpdateAddress_Root_Updates()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;

        await _svc.Spaces.UpdateAddressAsync(new UpdateSpaceAddressInput(root, new SpaceAddressInput("Izmir", "Konak", "Yeni Mah.", "Yeni Sk. 2")));

        var saved = await _svc.Spaces.GetAddressAsync(new GetSpaceAddressInput(root));
        Assert.Equal("Izmir", saved!.City);
        Assert.Equal("Yeni Sk. 2", saved.Address);
    }

    [Fact]
    public async Task Create_RootWithoutOrEmptyAddress_IsRejected()
    {
        var typeId = await NewTypeAsync();
        await AssertBusinessErrorAsync(
            () => _svc.Spaces.CreateAsync(Root(typeId, Code("R")) with { Address = null }),
            "Space.AddressRequired");
        await AssertBusinessErrorAsync(
            () => _svc.Spaces.CreateAsync(Root(typeId, Code("S")) with { Address = Blank }),
            "Space.AddressRequired");
    }

    [Fact]
    public async Task UpdateAddress_RootEmptyOrPartial_IsRejected()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;

        await AssertBusinessErrorAsync(() => _svc.Spaces.UpdateAddressAsync(new UpdateSpaceAddressInput(root, Blank)), "Space.AddressRequired");
        await AssertBusinessErrorAsync(
            () => _svc.Spaces.UpdateAddressAsync(new UpdateSpaceAddressInput(root, Address with { District = " " })), "Space.AddressRequired");
        Assert.NotNull(await _svc.Spaces.GetAddressAsync(new GetSpaceAddressInput(root)));
    }

    [Fact]
    public async Task Create_ChildWithAddress_SavesIt()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;

        var child = (await _svc.Spaces.CreateAsync(Child(root, typeId, Code("A")) with { Address = Address })).Id;

        var saved = await _svc.Spaces.GetAddressAsync(new GetSpaceAddressInput(child));
        Assert.Equal(Address, saved);
    }

    [Fact]
    public async Task Create_ChildWithoutOrBlankAddress_SavesNoAddress()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;

        var none = await AddChildAsync(root, typeId, Code("A"));
        var blank = (await _svc.Spaces.CreateAsync(Child(root, typeId, Code("B")) with { Address = Blank })).Id;

        Assert.Null(await _svc.Spaces.GetAddressAsync(new GetSpaceAddressInput(none)));
        Assert.Null(await _svc.Spaces.GetAddressAsync(new GetSpaceAddressInput(blank)));
        Assert.False(await _ctx.SpaceAddresses.IgnoreQueryFilters().AnyAsync(a => a.SpaceId == none || a.SpaceId == blank));
    }

    [Fact]
    public async Task Create_ChildWithPartialAddress_IsRejected()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;

        await AssertBusinessErrorAsync(
            () => _svc.Spaces.CreateAsync(Child(root, typeId, Code("A")) with { Address = Address with { Neighborhood = "" } }),
            "Space.AddressIncomplete");
    }

    [Fact]
    public async Task UpdateAddress_Child_CreatesUpdatesAndRemoves()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        var child = await AddChildAsync(root, typeId, Code("A"));
        Assert.Null(await _svc.Spaces.GetAddressAsync(new GetSpaceAddressInput(child)));

        await _svc.Spaces.UpdateAddressAsync(new UpdateSpaceAddressInput(child, Address));
        Assert.Equal(Address, await _svc.Spaces.GetAddressAsync(new GetSpaceAddressInput(child)));

        var changed = new SpaceAddressInput("Izmir", "Konak", "Yeni Mah.", "Yeni Sk. 2");
        await _svc.Spaces.UpdateAddressAsync(new UpdateSpaceAddressInput(child, changed));
        Assert.Equal(changed, await _svc.Spaces.GetAddressAsync(new GetSpaceAddressInput(child)));
        Assert.Equal(1, await _ctx.SpaceAddresses.CountAsync(a => a.SpaceId == child));

        await _svc.Spaces.UpdateAddressAsync(new UpdateSpaceAddressInput(child, Blank));
        Assert.Null(await _svc.Spaces.GetAddressAsync(new GetSpaceAddressInput(child)));
        Assert.True((await _ctx.SpaceAddresses.IgnoreQueryFilters().SingleAsync(a => a.SpaceId == child)).IsDeleted);
        Assert.NotNull(await _svc.Spaces.GetAddressAsync(new GetSpaceAddressInput(root)));

        await _svc.Spaces.UpdateAddressAsync(new UpdateSpaceAddressInput(child, Blank));
        await _svc.Spaces.UpdateAddressAsync(new UpdateSpaceAddressInput(child, Address));
        Assert.Equal(Address, await _svc.Spaces.GetAddressAsync(new GetSpaceAddressInput(child)));
    }

    [Fact]
    public async Task UpdateAddress_ChildPartial_IsRejectedAndKeepsExisting()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        var child = (await _svc.Spaces.CreateAsync(Child(root, typeId, Code("A")) with { Address = Address })).Id;

        await AssertBusinessErrorAsync(
            () => _svc.Spaces.UpdateAddressAsync(new UpdateSpaceAddressInput(child, Address with { City = "" })), "Space.AddressIncomplete");
        Assert.Equal(Address, await _svc.Spaces.GetAddressAsync(new GetSpaceAddressInput(child)));
    }

    [Fact]
    public async Task Create_RejectsTwentyFirstLevel()
    {
        var typeId = await NewTypeAsync();
        var current = (await _svc.Spaces.CreateAsync(Root(typeId, Code("L0")))).Id;
        for (var level = 1; level < SpaceTreePolicy.MaxDepth + 1; level++)
            current = await AddChildAsync(current, typeId, Code($"L{level}"));

        Assert.Equal(SpaceTreePolicy.MaxDepth, (await LoadAsync(current)).Depth);
        await AssertBusinessErrorAsync(() => AddChildAsync(current, typeId, Code("L20")), "Space.MaxDepth");
    }

    [Fact]
    public async Task Create_RejectsNestedReservable_UnderAndAboveReservable()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R"), usage: SpaceUsage.Reservable))).Id;
        var rentable = (await _svc.Spaces.CreateAsync(Root(typeId, Code("S")))).Id;
        var rentableChild = await AddChildAsync(rentable, typeId, Code("SC"));

        await AssertBusinessErrorAsync(
            () => AddChildAsync(root, typeId, Code("X"), usage: SpaceUsage.Reservable),
            "Space.NestedReservable");

        var belowReservable = await AddChildAsync(root, typeId, Code("Y"));
        await AssertBusinessErrorAsync(
            async () => await _svc.Spaces.UpdateAsync(Update(await LoadAsync(belowReservable)) with { Usage = SpaceUsage.Reservable }),
            "Space.NestedReservable");

        await AddChildAsync(rentableChild, typeId, Code("Z"), usage: SpaceUsage.Reservable);
        await AssertBusinessErrorAsync(
            async () => await _svc.Spaces.UpdateAsync(Update(await LoadAsync(rentable)) with { Usage = SpaceUsage.Reservable }),
            "Space.NestedReservable");
    }

    [Fact]
    public async Task Update_RejectsParentChange()
    {
        var typeId = await NewTypeAsync();
        var r1 = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R1")))).Id;
        var r2 = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R2")))).Id;
        var child = await AddChildAsync(r1, typeId, Code("C"));

        await AssertBusinessErrorAsync(
            async () => await _svc.Spaces.UpdateAsync(Update(await LoadAsync(child)) with { ParentId = r2 }),
            "Space.ParentChangeNotAllowed");
        await AssertBusinessErrorAsync(
            async () => await _svc.Spaces.UpdateAsync(Update(await LoadAsync(child)) with { ParentId = null }),
            "Space.ParentChangeNotAllowed");
    }

    [Fact]
    public async Task Deactivate_PropagatesToSubtree_NotToParent()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        var a = await AddChildAsync(root, typeId, Code("A"));
        var b = await AddChildAsync(a, typeId, Code("B"));
        var sibling = await AddChildAsync(root, typeId, Code("S"));

        await _svc.Spaces.DeactivateAsync(new DeactivateSpaceInput(a));

        _ctx.ChangeTracker.Clear();
        Assert.True((await LoadAsync(root)).IsActive);
        Assert.False((await LoadAsync(a)).IsActive);
        Assert.False((await LoadAsync(b)).IsActive);
        Assert.True((await LoadAsync(sibling)).IsActive);
        Assert.Equal(2, await _ctx.SpaceHistories.CountAsync(h => h.Field == SpaceHistoryField.Active && (h.SpaceId == a || h.SpaceId == b)));
    }

    [Fact]
    public async Task Activate_OpensOnlySelectedSpace_AndRejectsUnderInactiveParent()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        var a = await AddChildAsync(root, typeId, Code("A"));
        var b = await AddChildAsync(a, typeId, Code("B"));
        await _svc.Spaces.DeactivateAsync(new DeactivateSpaceInput(a));

        await AssertBusinessErrorAsync(() => _svc.Spaces.ActivateAsync(new ActivateSpaceInput(b)), "Space.ActivateWithInactiveParent");

        await _svc.Spaces.ActivateAsync(new ActivateSpaceInput(a));

        _ctx.ChangeTracker.Clear();
        Assert.True((await LoadAsync(a)).IsActive);
        Assert.False((await LoadAsync(b)).IsActive);
    }

    [Fact]
    public async Task Create_RejectsInactiveParent()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        var a = await AddChildAsync(root, typeId, Code("A"));
        await _svc.Spaces.DeactivateAsync(new DeactivateSpaceInput(a));

        await AssertBusinessErrorAsync(() => AddChildAsync(a, typeId, Code("B")), "Space.ParentInactive");
    }

    [Fact]
    public async Task Delete_IsRejected_WhenChildrenExist()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        await AddChildAsync(root, typeId, Code("A"));

        var preview = await _svc.Spaces.GetDeletePreviewAsync(new GetSpaceDeletePreviewInput(root));
        Assert.False(preview.CanDelete);
        await AssertBusinessErrorAsync(() => _svc.Spaces.DeleteAsync(new DeleteSpaceInput(root)), "Space.DeleteWithChildren");
    }

    [Fact]
    public async Task Delete_SoftDeletesSpaceAndLinkedDefinitions()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        var attributeId = await _svc.Attributes.CreateAsync(new SpaceAttributeInput($"ZA{_uid}", "Ozellik", AttributeDataType.Text, null));
        await _svc.Attributes.SaveValuesAsync(new SaveSpaceAttributeValuesInput(root, [new SpaceAttributeValueInput(attributeId, "deger")]));
        var category = new Category { Type = CategoryType.Tenant, Name = $"K{_uid}", Code = $"ZK{_uid}", Order = 1 };
        var chargeType = new ChargeType { Name = $"B{_uid}", Code = $"ZB{_uid}", SortOrder = 1 };
        _ctx.AddRange(category, chargeType);
        await _ctx.SaveChangesAsync();
        await _svc.Rates.SaveAsync(new SpaceRateInput(root, category.Id, chargeType.Id, CalculationMethod.Fixed, 10m, 20m));

        var preview = await _svc.Spaces.GetDeletePreviewAsync(new GetSpaceDeletePreviewInput(root));
        Assert.True(preview.CanDelete);
        Assert.True(preview.HasAddress);
        Assert.Single(preview.AttributeNames);
        Assert.Single(preview.RateDescriptions);

        await _svc.Spaces.DeleteAsync(new DeleteSpaceInput(root));

        _ctx.ChangeTracker.Clear();
        Assert.True((await _ctx.Spaces.IgnoreQueryFilters().SingleAsync(s => s.Id == root)).IsDeleted);
        Assert.True(await _ctx.SpaceAddresses.IgnoreQueryFilters().Where(x => x.SpaceId == root).AllAsync(x => x.IsDeleted));
        Assert.True(await _ctx.SpaceAttributeValues.IgnoreQueryFilters().Where(x => x.SpaceId == root).AllAsync(x => x.IsDeleted));
        Assert.True(await _ctx.SpaceRates.IgnoreQueryFilters().Where(x => x.SpaceId == root).AllAsync(x => x.IsDeleted));
        Assert.False(await _ctx.Spaces.AnyAsync(s => s.Id == root));
    }

    [Fact]
    public async Task Create_And_Update_ReturnAreaWarning_WithoutBlocking()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R"), area: 100m))).Id;
        var first = await _svc.Spaces.CreateAsync(Child(root, typeId, Code("A"), area: 60m));
        Assert.Empty(first.Warnings);

        var second = await _svc.Spaces.CreateAsync(Child(root, typeId, Code("B"), area: 50m));
        Assert.Contains(SpaceChangeWarning.ChildrenAreaExceedsParent, second.Warnings);

        var update = await _svc.Spaces.UpdateAsync(Update(await LoadAsync(first.Id)) with { Area = 70m });
        Assert.Contains(SpaceChangeWarning.ChildrenAreaExceedsParent, update.Warnings);
    }

    [Fact]
    public async Task History_RecordsCreatedNameAndTypeWithNames()
    {
        var oldTypeId = await NewTypeAsync("1");
        var newTypeId = await NewTypeAsync("2");
        var root = (await _svc.Spaces.CreateAsync(Root(oldTypeId, Code("R")))).Id;

        await _svc.Spaces.UpdateAsync(Update(await LoadAsync(root)) with { Name = "Yeni Ad", SpaceTypeId = newTypeId });

        var history = await _svc.Spaces.GetHistoryAsync(new GetSpaceHistoryInput(root));
        Assert.Contains(history, h => h.Field == SpaceHistoryField.Created);
        var name = Assert.Single(history, h => h.Field == SpaceHistoryField.Name);
        Assert.Equal($"Ad {Code("R")}", name.OldValue);
        Assert.Equal("Yeni Ad", name.NewValue);
        var type = Assert.Single(history, h => h.Field == SpaceHistoryField.Type);
        Assert.Equal($"Tur {_uid}1", type.OldValue);
        Assert.Equal($"Tur {_uid}2", type.NewValue);
        Assert.DoesNotContain(history, h => h.Field == SpaceHistoryField.Area);
    }

    [Fact]
    public async Task Code_MustBeUnique_UnderSameParentAndAmongRoots()
    {
        var typeId = await NewTypeAsync();
        var r1 = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R1")))).Id;
        var r2 = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R2")))).Id;

        await AssertBusinessErrorAsync(() => _svc.Spaces.CreateAsync(Root(typeId, Code("R1"))), "Space.CodeExists");

        await AddChildAsync(r1, typeId, Code("C"));
        await AssertBusinessErrorAsync(() => AddChildAsync(r1, typeId, Code("C")), "Space.CodeExists");
        await AddChildAsync(r2, typeId, Code("C"));
    }

    [Fact]
    public async Task GetTree_FillsOccupancyState_ForEachNode()
    {
        var data = new PreAllocationTestContext(_ctx);
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        var held = await AddChildAsync(root, typeId, Code("A"));
        var free = await AddChildAsync(root, typeId, Code("B"));
        var tenant = await data.NewTenantAsync();
        await data.AddAsync(held, tenant.Id, TestBusinessClock.Create().Now.AddDays(1));

        var tree = await _svc.Spaces.GetTreeAsync(new GetSpaceTreeInput(root));

        Assert.Equal(SpaceOccupancyState.PartiallyOccupied, tree.OccupancyState);
        Assert.Equal(SpaceOccupancyState.PreAllocated, tree.Children.Single(c => c.Id == held).OccupancyState);
        Assert.Equal(SpaceOccupancyState.Empty, tree.Children.Single(c => c.Id == free).OccupancyState);
    }

    [Fact]
    public async Task GetReservationRule_ReturnsOwnRule_WithoutSourceLabel()
    {
        var (_, child, _) = await NewRuleTreeAsync();

        var rule = Assert.IsType<SpaceReservationRuleDto>(await _svc.Spaces.GetReservationRuleAsync(new GetSpaceReservationRuleInput(child)));

        Assert.Equal(250m, rule.PeriodRate);
        Assert.Equal(30, rule.BillingPeriodMinutes);
        Assert.Equal(10, rule.FreeDurationMinutes);
        Assert.Equal(20m, rule.KdvRate);
        Assert.StartsWith("Rez Borc", rule.ChargeTypeName);
        Assert.Null(rule.InheritedFromName);
        Assert.Equal(await _ctx.RezervasyonTarifeler.Where(r => r.SpaceId == child).Select(r => r.Id).SingleAsync(), rule.OwnRuleId);
    }

    [Fact]
    public async Task GetReservationRule_UsesNearestAncestor_AndExposesOnlyItsName()
    {
        var (_, _, grandChild) = await NewRuleTreeAsync();

        var rule = Assert.IsType<SpaceReservationRuleDto>(await _svc.Spaces.GetReservationRuleAsync(new GetSpaceReservationRuleInput(grandChild)));

        Assert.Equal($"Ad {Code("A")}", rule.InheritedFromName);
        Assert.Equal(250m, rule.PeriodRate);
        Assert.Null(rule.OwnRuleId);
        Assert.Empty(typeof(SpaceReservationRuleDto).GetProperties()
            .Where(p => p.Name.EndsWith("Id", StringComparison.Ordinal) && p.Name != nameof(SpaceReservationRuleDto.OwnRuleId)));
    }

    [Fact]
    public async Task GetDescendantReservationRules_ReturnsOwnRulesOfAllLevels_ExcludingSelectedNode()
    {
        var (root, child, grandChild) = await NewRuleTreeAsync();
        var chargeTypeId = await _ctx.RezervasyonTarifeler.Where(r => r.SpaceId == child).Select(r => r.ChargeTypeId).SingleAsync();
        _ctx.RezervasyonTarifeler.Add(new ReservationRateOverride
        {
            SpaceId = grandChild, ChargeTypeId = chargeTypeId, FreeDurationMinutes = 0, BillingPeriodMinutes = 60,
            PeriodRate = 90m, KdvRate = 0m, IsActive = false
        });
        await _ctx.SaveChangesAsync();

        var fromRoot = await _svc.Spaces.GetDescendantReservationRulesAsync(new GetSpaceDescendantReservationRulesInput(root));
        Assert.Equal([child, grandChild], fromRoot.Select(r => r.SpaceId));
        var deep = fromRoot[1];
        Assert.Equal($"Ad {Code("A")} / Ad {Code("B")}", deep.RelativePath);
        Assert.Equal(90m, deep.PeriodRate);
        Assert.False(deep.IsActive);
        Assert.True(fromRoot[0].IsActive);

        var fromChild = Assert.Single(await _svc.Spaces.GetDescendantReservationRulesAsync(new GetSpaceDescendantReservationRulesInput(child)));
        Assert.Equal(grandChild, fromChild.SpaceId);
        Assert.Empty(await _svc.Spaces.GetDescendantReservationRulesAsync(new GetSpaceDescendantReservationRulesInput(grandChild)));
    }

    [Fact]
    public async Task GetDescendantReservationRules_OutOfScopeSpace_IsForbidden()
    {
        var (root, child, _) = await NewRuleTreeAsync();
        var scoped = new SpaceTestServices(_ctx, TestScopes.For((await LoadAsync(child)).Path));

        await AssertBusinessErrorAsync(() => scoped.Spaces.GetDescendantReservationRulesAsync(new GetSpaceDescendantReservationRulesInput(root)), "Space.Forbidden");
    }

    [Fact]
    public async Task GetEditLockInfo_IsTrueOnlyForOpenLeaseOnTheSpaceItself()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        var child = await AddChildAsync(root, typeId, Code("A"));
        Assert.False((await _svc.Spaces.GetEditLockInfoAsync(new GetSpaceEditLockInfoInput(root))).HasOpenLeaseForAreaLock);

        var today = TestBusinessClock.Create().Today;
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"EL{_uid}", Name = $"Kilit Kiraci {_uid}" };
        _ctx.Tenants.Add(tenant);
        await _ctx.SaveChangesAsync();
        _ctx.Leases.Add(new Lease
        {
            LeaseNo = $"EL-{_uid}",
            TenantId = tenant.Id,
            StartDate = today.AddDays(-30),
            EndDate = today.AddDays(30),
            Status = LeaseStatus.Active,
            Areas = [new LeaseArea { SpaceId = child, RentedArea = 10m, SnapshotPath = (await LoadAsync(child)).Path }]
        });
        await _ctx.SaveChangesAsync();

        Assert.True((await _svc.Spaces.GetEditLockInfoAsync(new GetSpaceEditLockInfoInput(child))).HasOpenLeaseForAreaLock);
        Assert.False((await _svc.Spaces.GetEditLockInfoAsync(new GetSpaceEditLockInfoInput(root))).HasOpenLeaseForAreaLock);
    }

    [Fact]
    public async Task GetEditLockInfo_OutOfScopeSpace_IsForbidden()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        var other = (await _svc.Spaces.CreateAsync(Root(typeId, Code("O")))).Id;
        var scoped = new SpaceTestServices(_ctx, TestScopes.For((await LoadAsync(root)).Path));

        await AssertBusinessErrorAsync(() => scoped.Spaces.GetEditLockInfoAsync(new GetSpaceEditLockInfoInput(other)), "Space.Forbidden");
    }

    [Fact]
    public async Task GetReservationRule_ReturnsNull_WhenNoRuleInChain()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;

        Assert.Null(await _svc.Spaces.GetReservationRuleAsync(new GetSpaceReservationRuleInput(root)));
    }

    [Fact]
    public async Task GetReservationRule_OutOfScopeSpace_IsForbidden_AndMissingSpace_IsNotFound()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        var other = (await _svc.Spaces.CreateAsync(Root(typeId, Code("O")))).Id;
        var scoped = new SpaceTestServices(_ctx, TestScopes.For((await LoadAsync(root)).Path));

        await AssertBusinessErrorAsync(() => scoped.Spaces.GetReservationRuleAsync(new GetSpaceReservationRuleInput(other)), "Space.Forbidden");
        var missing = await Assert.ThrowsAsync<BusinessException>(() => _svc.Spaces.GetReservationRuleAsync(new GetSpaceReservationRuleInput(int.MaxValue)));
        Assert.Equal(ErrorType.NotFound, missing.ErrorType);
    }

    private async Task<(int Root, int Child, int GrandChild)> NewRuleTreeAsync()
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, Code("R")))).Id;
        var child = await AddChildAsync(root, typeId, Code("A"), usage: SpaceUsage.Reservable);
        var grandChild = await AddChildAsync(child, typeId, Code("B"), usage: SpaceUsage.NotRentable);
        var chargeType = new ChargeType
        {
            Name = $"Rez Borc {_uid}",
            Code = $"RZB_{_uid}",
            Behavior = ChargeTypeBehavior.ReservationSpecific
        };
        _ctx.ChargeTypes.Add(chargeType);
        await _ctx.SaveChangesAsync();
        _ctx.RezervasyonTarifeler.Add(new ReservationRateOverride
        {
            SpaceId = child,
            ChargeTypeId = chargeType.Id,
            FreeDurationMinutes = 10,
            BillingPeriodMinutes = 30,
            PeriodRate = 250m,
            KdvRate = 20m
        });
        await _ctx.SaveChangesAsync();
        return (root, child, grandChild);
    }
}
