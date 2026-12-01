using KiraTakip.Infrastructure.Validation;
using KiraTakip.Models.Enums;
using KiraTakip.Web.DependencyInjection;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Tests;

public class LeaseSpaceSelectionValidatorTests
{
    private static CreateLeaseViewModel ValidCreate(params int[] spaceIds) => new()
    {
        SpaceIds = [.. spaceIds],
        TenantId = 3,
        StartDate = new DateTime(2030, 1, 1),
        EndDate = new DateTime(2030, 12, 31),
        DueDateRuleType = DueDateRuleType.FixedDayOfMonth,
        DueDay = 5
    };

    private static LeaseDraftViewModel ValidDraft(params int[] spaceIds) => new()
    {
        LeaseId = 7,
        RowVersion = [1],
        SpaceIds = [.. spaceIds],
        TenantId = 3,
        StartDate = new DateTime(2030, 1, 1),
        EndDate = new DateTime(2030, 12, 31),
        DueDateRuleType = DueDateRuleType.FixedDayOfMonth,
        DueDay = 5
    };

    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { 0 })]
    [InlineData(new[] { 4, -1 })]
    [InlineData(new[] { 4, 4 })]
    public void CreateValidator_RejectsEmptyInvalidOrDuplicateSpaceList_OnSpaceIdsField(int[] spaceIds)
    {
        var result = new CreateLeaseViewModelValidator().Validate(ValidCreate(spaceIds));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Field == "SpaceIds");
    }

    [Theory]
    [InlineData(new[] { 4 })]
    [InlineData(new[] { 4, 9, 12 })]
    public void CreateValidator_AcceptsOneOrMoreDistinctSpaces(int[] spaceIds)
    {
        var result = new CreateLeaseViewModelValidator().Validate(ValidCreate(spaceIds));

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { 0 })]
    [InlineData(new[] { 4, 4 })]
    public void DraftValidator_RejectsEmptyInvalidOrDuplicateSpaceList_OnSpaceIdsField(int[] spaceIds)
    {
        var result = new LeaseDraftViewModelValidator().Validate(ValidDraft(spaceIds));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Field == "SpaceIds");
    }

    [Fact]
    public void DraftValidator_AcceptsMultipleSpaces()
    {
        Assert.True(new LeaseDraftViewModelValidator().Validate(ValidDraft(4, 9)).IsValid);
    }

    [Fact]
    public void FormViewModels_DoNotExposeEditableRentedArea()
    {
        Assert.Null(typeof(CreateLeaseViewModel).GetProperty("RentedArea"));
        Assert.Null(typeof(LeaseDraftViewModel).GetProperty("RentedArea"));
        Assert.Null(typeof(ILeaseFormViewModel).GetProperty("RentedArea"));
    }

    [Fact]
    public void TreeQueryValidator_RequiresRootAndValidDateRange()
    {
        var validator = new GetLeaseSpaceTreeViewModelValidator();
        var valid = new GetLeaseSpaceTreeViewModel
        {
            RootId = 2,
            StartDate = new DateTime(2030, 1, 1),
            EndDate = new DateTime(2030, 2, 1),
            TenantId = 4,
            LeaseId = 9
        };

        Assert.True(validator.Validate(valid).IsValid);
        Assert.False(validator.Validate(new GetLeaseSpaceTreeViewModel { RootId = 0, StartDate = valid.StartDate, EndDate = valid.EndDate }).IsValid);
        Assert.False(validator.Validate(new GetLeaseSpaceTreeViewModel { RootId = 2, StartDate = valid.EndDate, EndDate = valid.StartDate }).IsValid);
        Assert.False(validator.Validate(new GetLeaseSpaceTreeViewModel { RootId = 2, StartDate = default, EndDate = valid.EndDate }).IsValid);
        Assert.False(validator.Validate(new GetLeaseSpaceTreeViewModel { RootId = 2, StartDate = valid.StartDate, EndDate = valid.EndDate, TenantId = 0 }).IsValid);
    }

    [Fact]
    public void PreviewQueryValidator_RequiresAtLeastOneSpaceAndValidRange()
    {
        var validator = new GetLeasePreAllocationPreviewViewModelValidator();
        var valid = new GetLeasePreAllocationPreviewViewModel
        {
            SpaceIds = [1],
            TenantIds = [2],
            StartDate = new DateTime(2030, 1, 1),
            EndDate = new DateTime(2030, 2, 1)
        };

        Assert.True(validator.Validate(valid).IsValid);
        valid.SpaceIds = [];
        Assert.False(validator.Validate(valid).IsValid);
        valid.SpaceIds = [1];
        valid.EndDate = valid.StartDate;
        Assert.False(validator.Validate(valid).IsValid);
    }

    [Fact]
    public void NewQueryValidators_AreDiscoveredByValidationModule()
    {
        var services = new ServiceCollection().AddValidationModule().BuildServiceProvider();

        Assert.NotNull(services.GetService<IValidator<GetLeaseSpaceTreeViewModel>>());
        Assert.NotNull(services.GetService<IValidator<GetLeasePreAllocationPreviewViewModel>>());
        Assert.NotNull(services.GetService<IValidator<CreateLeaseViewModel>>());
    }
}
