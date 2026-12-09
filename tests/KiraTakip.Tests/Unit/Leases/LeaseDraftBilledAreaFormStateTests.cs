using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Tests;

public class LeaseDraftBilledAreaFormStateTests
{
    private static LeaseDraftViewModel StoredDraft() => new()
    {
        SpaceIds = [1, 2],
        BilledAreas = [new() { SpaceId = 1, BilledArea = 5m }, new() { SpaceId = 2, BilledArea = 8m }],
        SavedBilledAreas = [new() { SpaceId = 1, BilledArea = 5m }, new() { SpaceId = 2, BilledArea = 8m }]
    };

    [Fact]
    public void RejectedPost_WithoutRemovedSpace_KeepsItsSavedBilledArea()
    {
        var model = StoredDraft();
        var posted = new LeaseDraftViewModel
        {
            SpaceIds = [2],
            BilledAreas = [new() { SpaceId = 2, BilledArea = 9m }]
        };

        model.ApplyPostedFields(posted);

        var current = LeaseBilledAreaFormState.ToDictionary(model.BilledAreas);
        var saved = LeaseBilledAreaFormState.ToDictionary(model.SavedBilledAreas);
        Assert.Equal(9m, current[2]);
        Assert.False(current.ContainsKey(1));
        Assert.Equal(5m, saved[1]);
        Assert.Equal(8m, saved[2]);
    }

    [Fact]
    public void RejectedPost_WithoutBilledRows_KeepsStoredValues()
    {
        var model = StoredDraft();

        model.ApplyPostedFields(new LeaseDraftViewModel { SpaceIds = [1, 2] });

        Assert.Equal(5m, LeaseBilledAreaFormState.ToDictionary(model.BilledAreas)[1]);
        Assert.Equal(5m, LeaseBilledAreaFormState.ToDictionary(model.SavedBilledAreas)[1]);
    }
}
