using System.Text.Encodings.Web;
using KiraTakip.Web.Authorization;
using KiraTakip.Web.Models.Uni;
using KiraTakip.Web.TagHelpers.Uni;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.Routing;

namespace KiraTakip.Tests.Unit.Web;

public sealed class UniComponentsTests
{
    [Fact]
    public void UniTreeBuilder_BuildsCollapsibleFolderHierarchyFromPathLabels()
    {
        var items = new[]
        {
            new UniTreeItem("h101", "Ofis 101", "A Blok / 1. Kat / Ofis 101"),
            new UniTreeItem("h102", "Ofis 102", "A Blok / 1. Kat / Ofis 102"),
            new UniTreeItem("h201", "Ofis 201", "A Blok / 2. Kat / Ofis 201")
        };

        var tree = UniTreeBuilder.Build(items);

        Assert.Equal(6, tree.Count);
        var root = Assert.Single(tree, n => n.Depth == 0);
        Assert.Equal("A Blok", root.Label);
        Assert.False(root.Selectable);
        Assert.True(root.HasChildren);

        var leaves = tree.Where(n => n.Selectable).ToList();
        Assert.Equal(3, leaves.Count);
        Assert.All(leaves, leaf => Assert.Equal(2, leaf.Depth));
    }

    [Fact]
    public void UniTreeBuilder_PreservesSelectableParentWhenParentIsAlsoInItems()
    {
        var items = new[]
        {
            new UniTreeItem("bA", "A Blok", "A Blok"),
            new UniTreeItem("f1", "1. Kat", "A Blok / 1. Kat")
        };

        var tree = UniTreeBuilder.Build(items);

        Assert.Equal(2, tree.Count);
        Assert.True(tree[0].Selectable);
        Assert.Equal("bA", tree[0].Value);
        Assert.True(tree[0].HasChildren);
        Assert.Equal(tree[0].Id, tree[1].ParentId);
    }

    [Fact]
    public async Task UniFormActions_RendersCancelBeforeSubmitAndRespectsPermission()
    {
        var allowed = new UniFormActionsTagHelper(new FakePermissionService(true))
        {
            CancelUrl = "/Space",
            CancelText = "Vazgeç",
            SubmitText = "Kaydet",
            Permission = "Space.Create"
        };
        var allowedOutput = await ExecuteAsync("uni-form-actions", allowed);
        var html = allowedOutput.Content.GetContent();

        var cancelIndex = html.IndexOf("Vazgeç", StringComparison.Ordinal);
        var submitIndex = html.IndexOf("Kaydet", StringComparison.Ordinal);
        Assert.True(cancelIndex >= 0 && submitIndex > cancelIndex);

        var denied = new UniFormActionsTagHelper(new FakePermissionService(false))
        {
            CancelUrl = "/Space",
            SubmitText = "Kaydet",
            Permission = "Space.Create"
        };
        var deniedOutput = await ExecuteAsync("uni-form-actions", denied);
        Assert.Contains("Vazgeç", deniedOutput.Content.GetContent());
        Assert.DoesNotContain("Kaydet", deniedOutput.Content.GetContent());
    }

    [Fact]
    public void UniSelect_PreservesInvalidAttemptedValueFromModelState()
    {
        var viewContext = CreateViewContext();
        viewContext.ViewData.ModelState.SetModelValue("Usage", "GecersizDeger", "GecersizDeger");
        viewContext.ViewData.ModelState.AddModelError("Usage", "Geçersiz kullanım.");

        var vm = NewSelect(viewContext, "Rentable").BuildViewModel();

        Assert.Equal("GecersizDeger", vm.InvalidAttemptedValue);
        Assert.Equal(string.Empty, vm.Value);
    }

    [Fact]
    public void UniSelect_WithoutPlaceholder_SelectsFirstEnabledOptionLikeNativeSelect()
    {
        var helper = NewSelect(CreateViewContext(), null);
        helper.Items = [new UniOption("X", "Pasif", Disabled: true), new UniOption("Rentable", "Kiralanabilir")];

        Assert.Equal("Rentable", helper.BuildViewModel().Value);
    }

    [Fact]
    public void UniSelect_WithPlaceholder_KeepsEmptyValue()
    {
        var helper = NewSelect(CreateViewContext(), null);
        helper.Placeholder = "Seçiniz";

        Assert.Equal(string.Empty, helper.BuildViewModel().Value);
    }

    [Fact]
    public void UniSelect_WithPlaceholder_UnknownValue_FallsBackToEmpty()
    {
        var helper = NewSelect(CreateViewContext(), "Bayat");
        helper.Placeholder = "Seçiniz";

        Assert.Equal(string.Empty, helper.BuildViewModel().Value);
    }

    [Theory]
    [InlineData("auto", 8, false)]
    [InlineData("auto", 9, true)]
    [InlineData("true", 2, true)]
    [InlineData("false", 20, false)]
    public void UniSelect_ShowsSearchByModeAndItemCount(string mode, int count, bool expected)
    {
        var helper = NewSelect(CreateViewContext(), null);
        helper.Search = mode;
        helper.Items = Enumerable.Range(1, count).Select(i => new UniOption(i.ToString(), $"Seçenek {i}")).ToList();

        Assert.Equal(expected, helper.BuildViewModel().ShowSearch);
    }

    private static UniSelectTagHelper NewSelect(ViewContext viewContext, string? value) => new(null!)
    {
        ViewContext = viewContext,
        Name = "Usage",
        Value = value,
        Items =
        [
            new UniOption("Rentable", "Kiralanabilir"),
            new UniOption("NotRentable", "Kiralanamaz")
        ]
    };

    private static async Task<TagHelperOutput> ExecuteAsync(string tagName, TagHelper helper, string childHtml = "")
    {
        var ctx = new TagHelperContext(tagName, new TagHelperAttributeList(), new Dictionary<object, object>(), "id");
        var output = new TagHelperOutput(
            tagName,
            new TagHelperAttributeList(),
            (_, _) =>
            {
                var content = new DefaultTagHelperContent();
                content.SetHtmlContent(childHtml);
                return Task.FromResult<TagHelperContent>(content);
            });
        await helper.ProcessAsync(ctx, output);
        return output;
    }

    private static ViewContext CreateViewContext()
    {
        var httpContext = new DefaultHttpContext();
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        var viewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary());
        return new ViewContext(actionContext, new DummyView(), viewData, new TempDataDictionary(httpContext, new DummyTempDataProvider()), TextWriter.Null, new HtmlHelperOptions());
    }

    private sealed class FakePermissionService(bool allow) : ICurrentUserPermissionService
    {
        public Task<bool> HasPermissionAsync(string? permission, CancellationToken ct = default) => Task.FromResult(allow);
        public Task<bool> HasModuleAccessAsync(string? modulePrefix, CancellationToken ct = default) => Task.FromResult(allow);
        public Task<bool> HasPermissionAsync(System.Security.Claims.ClaimsPrincipal? principal, string? permission, CancellationToken ct = default) => Task.FromResult(allow);
        public Task<bool> HasModuleAccessAsync(System.Security.Claims.ClaimsPrincipal? principal, string? modulePrefix, CancellationToken ct = default) => Task.FromResult(allow);
    }

    private sealed class DummyView : IView
    {
        public string Path => string.Empty;
        public Task RenderAsync(ViewContext context) => Task.CompletedTask;
    }

    private sealed class DummyTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}
