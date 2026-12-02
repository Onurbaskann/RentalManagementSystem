using System.ComponentModel.DataAnnotations;
using System.Reflection;
using KiraTakip.Authorization;
using KiraTakip.Domain.Charges;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.DependencyInjection;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Tests;

public class LeaseLifecyclePreviewWebTests
{
    [Theory]
    [InlineData(nameof(LeaseController.ExtensionPreview))]
    [InlineData(nameof(LeaseController.RegenerationPreview))]
    [InlineData(nameof(LeaseController.GroupExtensionPreview))]
    public void PreviewEndpoints_AreGetAndLeaseModuleProtected(string actionName)
    {
        var method = Assert.Single(typeof(LeaseController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(candidate => candidate.Name == actionName));

        Assert.NotNull(method.GetCustomAttribute<HttpGetAttribute>());
        Assert.Null(method.GetCustomAttribute<HttpPostAttribute>());
        Assert.Equal(
            PermissionCatalog.Lease.Module,
            Assert.Single(method.GetCustomAttributes<AuthorizeAttribute>()).Policy);
    }

    [Fact]
    public void PreviewInputs_HaveValidators()
    {
        var services = new ServiceCollection().AddValidationModule().BuildServiceProvider();

        Assert.NotNull(services.GetService<KiraTakip.Infrastructure.Validation.IValidator<GetLeaseExtensionPreviewViewModel>>());
        Assert.NotNull(services.GetService<KiraTakip.Infrastructure.Validation.IValidator<GetLeaseGroupExtensionPreviewViewModel>>());
        Assert.NotNull(services.GetService<KiraTakip.Infrastructure.Validation.IValidator<GetRegenerationPreviewViewModel>>());
    }

    [Fact]
    public void PreviewValidators_RequireIdAndDate()
    {
        Assert.False(new GetLeaseExtensionPreviewViewModelValidator().Validate(new GetLeaseExtensionPreviewViewModel()).IsValid);
        Assert.False(new GetLeaseGroupExtensionPreviewViewModelValidator().Validate(new GetLeaseGroupExtensionPreviewViewModel()).IsValid);
        Assert.False(new GetRegenerationPreviewViewModelValidator().Validate(new GetRegenerationPreviewViewModel()).IsValid);
        Assert.True(new GetRegenerationPreviewViewModelValidator().Validate(
            new GetRegenerationPreviewViewModel { LeaseId = 1, StartDate = new DateTime(2027, 1, 1) }).IsValid);
    }

    [Fact]
    public void ExtendAndRegenerateValidators_ValidateRateDecisions()
    {
        var invalid = new LeaseRateDecisionFormModel { LeaseAreaId = 1, ChargeTypeId = 2 };
        var notCharged = new LeaseRateDecisionFormModel { LeaseAreaId = 1, ChargeTypeId = 3, NotCharged = true };

        Assert.False(new ExtendLeaseViewModelValidator().Validate(new ExtendLeaseViewModel
        {
            NewEndDate = new DateTime(2028, 1, 1),
            RateDecisions = [invalid]
        }).IsValid);
        Assert.True(new ExtendLeaseViewModelValidator().Validate(new ExtendLeaseViewModel
        {
            NewEndDate = new DateTime(2028, 1, 1),
            RateDecisions = [notCharged]
        }).IsValid);
        Assert.False(new RegenerateLeaseViewModelValidator().Validate(new RegenerateLeaseViewModel
        {
            StartDate = new DateTime(2027, 1, 1),
            RateDecisions = [invalid]
        }).IsValid);
        Assert.False(new ExtendLeaseGroupViewModelValidator().Validate(new ExtendLeaseGroupViewModel
        {
            GroupId = 1,
            RowVersion = [1],
            NewEndDate = new DateTime(2028, 1, 1),
            RateDecisions = [invalid]
        }).IsValid);
    }

    [Fact]
    public void RegenerateSignature_KeepsEmptyStringInsteadOfNull()
    {
        var property = typeof(RegenerateLeaseViewModel).GetProperty(nameof(RegenerateLeaseViewModel.ProtectedSignature))!;

        Assert.False(property.GetCustomAttribute<DisplayFormatAttribute>()!.ConvertEmptyStringToNull);
    }

    [Fact]
    public void RetainedChargeMessage_ListsPeriodAndAmount_OrNothingWhenEmpty()
    {
        Assert.Null(RetainedChargeMessage.Build([]));

        var message = RetainedChargeMessage.Build(
        [
            new RetainedChargeDto(2, "T-2", new DateTime(2027, 3, 1), ChargeStatus.Paid, 1500m),
            new RetainedChargeDto(1, "T-1", new DateTime(2027, 2, 1), ChargeStatus.PartiallyPaid, 1000m)
        ]);

        Assert.StartsWith(RetainedChargeMessage.Prefix, message);
        Assert.Contains("Şubat 2027 (1.000,00 ₺), Mart 2027 (1.500,00 ₺)", message);
        Assert.EndsWith(RetainedChargeMessage.Suffix, message);
    }

    [Fact]
    public void DecisionCell_ForMissingLineWithPreviousSpecificPrice_PrefillsOldValuesAndRequiresChoice()
    {
        var cell = LeaseRateDecisionCellViewModel.FromExtension(7, ExtensionLine(
            isMissing: true, oldSource: LeaseRateSource.LeaseSpecific, oldUnit: 800m));

        Assert.True(cell.NeedsDecision);
        Assert.False(cell.BlocksNotCharged);
        Assert.Equal(800m, cell.UnitValue);
        Assert.Equal(CalculationMethod.Fixed, cell.Method);
        Assert.True(cell.HasOld);
        Assert.Equal("L7A11T22", cell.Key);
    }

    [Fact]
    public void DecisionCell_ForMissingLineWithoutPreviousSpecificPrice_StaysEmpty()
    {
        var cell = LeaseRateDecisionCellViewModel.FromExtension(7, ExtensionLine(
            isMissing: true, oldSource: LeaseRateSource.GeneralRate, oldUnit: 800m));

        Assert.Null(cell.UnitValue);
        Assert.True(cell.HasOld);
    }

    [Fact]
    public void DecisionCell_ForRegenerationRentLine_BlocksNotCharged()
    {
        var line = new RegenerationRateLineDto(
            11, 3, 22, "Kira", LeaseRateSource.LeaseSpecific, CalculationMethod.Fixed, 500m, 20m,
            new DateTime(2027, 1, 1), null, false,
            NeedsDecision: true, BlocksNotCharged: true);

        var cell = LeaseRateDecisionCellViewModel.FromRegeneration(7, line);

        Assert.True(cell.BlocksNotCharged);
        Assert.Equal(500m, cell.UnitValue);
    }

    [Fact]
    public void DecisionCell_ForExtensionLineWithCurrentRateAndPreviousSpecificPrice_PrefillsOldPrice()
    {
        var cell = LeaseRateDecisionCellViewModel.FromExtension(7, ExtensionLine(
            isMissing: false, oldSource: LeaseRateSource.LeaseSpecific, oldUnit: 800m));

        Assert.False(cell.NeedsDecision);
        Assert.Equal(800m, cell.UnitValue);
        Assert.Equal(20m, cell.KdvRate);
    }

    [Fact]
    public void DecisionCell_ForExtensionLineWithCurrentRateWithoutPreviousSpecificPrice_UsesCurrentRate()
    {
        var cell = LeaseRateDecisionCellViewModel.FromExtension(7, ExtensionLine(
            isMissing: false, oldSource: LeaseRateSource.GeneralRate, oldUnit: 800m));

        Assert.Equal(900m, cell.UnitValue);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DecisionCell_ForRegenerationLineWithPreviousSpecificPrice_PrefillsOldPrice(bool needsDecision)
    {
        var cell = LeaseRateDecisionCellViewModel.FromRegeneration(7, RegenerationLine(
            LeaseRateSource.LeaseSpecific, needsDecision ? null : 1000m, needsDecision));

        Assert.Equal(needsDecision, cell.NeedsDecision);
        Assert.Equal(800m, cell.UnitValue);
        Assert.Equal(20m, cell.KdvRate);
    }

    [Fact]
    public void DecisionCell_ForRegenerationLineWithoutPreviousSpecificPrice_UsesCurrentRate()
    {
        var cell = LeaseRateDecisionCellViewModel.FromRegeneration(7, RegenerationLine(
            LeaseRateSource.SpaceRate, 1000m, false));

        Assert.Equal(1000m, cell.UnitValue);
    }

    private static RegenerationRateLineDto RegenerationLine(
        LeaseRateSource oldSource, decimal? currentUnit, bool needsDecision)
        => new(
            11, 3, 22, "Aidat", oldSource, CalculationMethod.Fixed, 800m, 20m,
            new DateTime(2027, 1, 1), null, false,
            currentUnit == null ? null : LeaseRateSource.SpaceRate,
            currentUnit == null ? null : CalculationMethod.Fixed,
            currentUnit,
            currentUnit == null ? null : 10m,
            needsDecision);

    [Fact]
    public void RegenerationViewModel_SplitsMonthsByClass()
    {
        var preview = new RegenerationPreviewDto(
            1,
            new DateTime(2027, 1, 1),
            [
                new RegenerationMonthDto(1, "A", new DateTime(2027, 2, 1), ChargeStatus.Paid, 10m, ChargeRegenerationClass.Protected),
                new RegenerationMonthDto(2, "B", new DateTime(2027, 1, 1), ChargeStatus.Pending, 10m, ChargeRegenerationClass.Delete),
                new RegenerationMonthDto(3, "C", new DateTime(2027, 3, 1), ChargeStatus.Pending, 10m, ChargeRegenerationClass.TrackedCancel)
            ],
            [],
            "1");

        var model = new LeaseRegenerationPreviewViewModel { Preview = preview };

        Assert.Equal(1, Assert.Single(model.ProtectedMonths).ChargeId);
        Assert.Equal(2, Assert.Single(model.DeletedMonths).ChargeId);
        Assert.Equal(3, Assert.Single(model.TrackedCancelMonths).ChargeId);
    }

    private static LeaseExtensionRateLineDto ExtensionLine(bool isMissing, LeaseRateSource? oldSource, decimal? oldUnit)
        => new(
            new LeaseRateFreezeLine(
                11, 3, "Alan", "Kök/Alan", 22, "Kira", "KIRA", ChargeTypeBehavior.MonthlyFixed,
                isMissing ? null : LeaseRateSource.SpaceRate,
                isMissing ? null : CalculationMethod.Fixed,
                isMissing ? null : 900m,
                isMissing ? null : 20m,
                null, null, null, isMissing, false),
            oldSource,
            oldSource == null ? null : CalculationMethod.Fixed,
            oldUnit,
            oldUnit == null ? null : 20m,
            false,
            isMissing,
            22m,
            isMissing ? 0m : 900m);

    [Fact]
    public void DecisionCell_ForRentExtensionLine_CarriesServerMonthlyAmountAndArea()
    {
        var line = new LeaseExtensionRateLineDto(
            new LeaseRateFreezeLine(
                11, 3, "Ofis", "Kök/Ofis", 22, "Kira", KiraTakip.Models.Constants.BorcTipiConsts.Kira,
                ChargeTypeBehavior.MonthlyFixed, LeaseRateSource.SpaceRate, CalculationMethod.M2, 500m, 20m,
                null, null, null, false, false),
            LeaseRateSource.SpaceRate, CalculationMethod.M2, 400m, 20m, false, false,
            80m, 40000m);

        var cell = LeaseRateDecisionCellViewModel.FromExtension(7, line);
        var json = System.Text.Json.JsonSerializer.Serialize(
            cell.ToConfig(), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

        Assert.True(cell.IsRent);
        Assert.Contains("\"rent\":true", json);
        Assert.Contains("\"area\":\"80\"", json);
        Assert.Contains("\"amount\":\"40000\"", json);
    }
}
