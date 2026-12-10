using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;
using System.Reflection;

namespace KiraTakip.Tests;

public class BilledAreaUiArchitectureTests
{
    private static readonly string WebRoot = FindWebRoot();

    [Fact]
    public void LeaseFormViewModels_CarryBilledAreasAndPermissionFlag()
    {
        foreach (var type in new[] { typeof(CreateLeaseViewModel), typeof(LeaseDraftViewModel) })
        {
            Assert.Equal(typeof(List<LeaseBilledAreaFormItem>), type.GetProperty(nameof(ILeaseFormViewModel.BilledAreas))?.PropertyType);
            Assert.Equal(typeof(bool), type.GetProperty(nameof(ILeaseFormViewModel.CanEditBilledArea))?.PropertyType);
        }
    }

    [Fact]
    public void LeaseController_PassesBilledAreasAndPermissionToAllSingleLeaseWrites()
    {
        var controller = Read("Controllers", "LeaseController.cs");

        Assert.Equal(3, CountOccurrences(controller, "ToBilledAreaInputs(viewModel.BilledAreas)"));
        Assert.Equal(2, CountOccurrences(controller, "canEditBilledArea));"));
        Assert.DoesNotContain("viewModel.CanEditBilledArea));", controller);
        Assert.Equal(5, CountOccurrences(controller, "HasPermissionAsync(PermissionCatalog.Lease.EditBilledArea)"));
        Assert.Contains("CanEditBilledArea = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.EditBilledArea)", controller);
        Assert.Contains("BilledArea = area.RentedArea", controller);
        Assert.Contains("SavedBilledAreas = draft.Areas", controller);
    }

    [Fact]
    public void SpacePicker_UsesSavedBilledAreasForReselectAndChangeCheck()
    {
        var picker = Read("wwwroot", "js", "lease-space-select.js");
        var select = Read("Views", "Lease", "_LeaseSpaceSelectScripts.cshtml");
        var scripts = Read("Views", "Lease", "_LeaseFormScripts.cshtml");

        Assert.Contains("savedBilledAreas = Model.SavedBilledAreas", select);
        Assert.Contains("LeaseBilledAreaFormState.ToDictionary(Model.SavedBilledAreas)", scripts);
        Assert.Contains("const saved = savedBilled(entry.id, entry.area);", picker);
        Assert.Contains("savedBilledArea: saved", picker);
    }

    [Fact]
    public void LeaseForm_ShowsPerSpaceBilledInputWithoutLockedText()
    {
        var form = Read("Views", "Lease", "_LeaseForm.cshtml");
        var picker = Read("Views", "Lease", "_LeaseSpaceSelect.cshtml");
        var scripts = Read("Views", "Lease", "_LeaseFormScripts.cshtml");

        Assert.DoesNotContain("burada değiştirilemez", form);
        Assert.Contains("Toplam faturalanan m²", picker);
        Assert.Contains("BilledAreas[${index}].BilledArea", picker);
        Assert.Contains("BilledAreas[${index}].SpaceId", picker);
        Assert.Contains("BilledAreaInputs", picker);
        Assert.Contains("spaceArea() { return this.totalBilledArea(); }", scripts);
        Assert.Contains("Faturalanan alan farklı", scripts);
        Assert.Contains("canEditBilledArea", scripts);
    }

    [Fact]
    public void ConfirmDialog_SupportsOptionalLines()
    {
        Assert.Contains("lines = []", Read("wwwroot", "js", "site.js"));
        Assert.Contains("$store.confirm.lines", Read("Views", "Shared", "_ConfirmDialog.cshtml"));
    }

    [Fact]
    public void Timeline_LabelsBilledAreaChanged()
        => Assert.Contains(
            $"LeaseReviewActionType.{nameof(LeaseReviewActionType.BilledAreaChanged)} => \"Faturalanan alan değişti\"",
            Read("Views", "Lease", "_LeaseReviewTimeline.cshtml"));

    [Fact]
    public void PermissionTreePicker_HighlightsEditBilledArea()
    {
        var field = typeof(PermissionTreePickerViewModelFactory)
            .GetField("HighlightedActionSegments", BindingFlags.NonPublic | BindingFlags.Static);

        var segments = Assert.IsAssignableFrom<IEnumerable<string>>(field?.GetValue(null));
        Assert.Contains("EditBilledArea", segments);
    }

    [Fact]
    public void TenantPortalLeaseDetails_ShowsOnlyBilledAreaForSingleLease()
    {
        var view = Read("Views", "TenantLease", "Details.cshtml");

        Assert.DoesNotContain("displayedArea =", view);
        Assert.DoesNotContain("?? leaseDetails.SpaceArea", view);
        Assert.Contains("leaseDetails.RentedArea.M2()", view);
        Assert.Contains("'lik alanın", view);
    }

    private static int CountOccurrences(string text, string value)
        => text.Split(value).Length - 1;

    private static string Read(params string[] segments)
        => File.ReadAllText(Path.Combine([WebRoot, .. segments]));

    private static string FindWebRoot()
    {
        foreach (var startPath in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(startPath);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, "src", "KiraTakip.Web");
                if (Directory.Exists(candidate)) return candidate;
                directory = directory.Parent;
            }
        }

        throw new DirectoryNotFoundException("src/KiraTakip.Web proje yolu bulunamadı.");
    }
}
