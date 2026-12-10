using KiraTakip.Web.Models.Common;
using KiraTakip.Web.Models.Uni;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace KiraTakip.Web.TagHelpers.Uni;

public abstract class UniPartialTagHelperBase(IHtmlHelper htmlHelper) : TagHelper
{
    protected IHtmlHelper HtmlHelper => htmlHelper;

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    protected async Task RenderPartialAsync(TagHelperOutput output, string partialName, object? model)
    {
        ((IViewContextAware)htmlHelper).Contextualize(ViewContext);
        output.TagName = null;
        var html = await htmlHelper.PartialAsync(partialName, model);
        output.Content.SetHtmlContent(html);
    }

    protected (string EffectiveValue, string? InvalidAttempted) ResolveModelStateValue(string? name, string? fallback, Func<string, bool> exists)
    {
        var effective = fallback ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name)
            || ViewContext?.ViewData?.ModelState == null
            || !ViewContext.ViewData.ModelState.TryGetValue(name, out var entry)
            || string.IsNullOrEmpty(entry.AttemptedValue))
        {
            return (effective, null);
        }

        if (exists(entry.AttemptedValue))
            return (entry.AttemptedValue, null);

        return entry.Errors.Count > 0
            ? (string.Empty, entry.AttemptedValue)
            : (effective, null);
    }
}

/// <summary>
/// Projedeki tek düz açılır liste. search="auto" (varsayılan) seçenek sayısı <see cref="AutoSearchThreshold"/>'ı
/// geçince arama kutusu gösterir; "true"/"false" zorlar. Placeholder verilirse listenin başında boş seçenek olur;
/// verilmez ve değer eşleşmezse tarayıcı select'i gibi ilk seçilebilir seçenek seçili gelir.
/// </summary>
[HtmlTargetElement("uni-select")]
public sealed class UniSelectTagHelper(IHtmlHelper htmlHelper) : UniPartialTagHelperBase(htmlHelper)
{
    public const int AutoSearchThreshold = 8;

    [HtmlAttributeName("name")]
    public string Name { get; set; } = string.Empty;

    [HtmlAttributeName("id")]
    public string? Id { get; set; }

    [HtmlAttributeName("items")]
    public IEnumerable<UniOption>? Items { get; set; }

    [HtmlAttributeName("value")]
    public string? Value { get; set; }

    [HtmlAttributeName("placeholder")]
    public string? Placeholder { get; set; }

    [HtmlAttributeName("search")]
    public string Search { get; set; } = "auto";

    [HtmlAttributeName("search-placeholder")]
    public string SearchPlaceholder { get; set; } = "Ara…";

    [HtmlAttributeName("empty-text")]
    public string EmptyText { get; set; } = "Sonuç bulunamadı.";

    [HtmlAttributeName("allow-clear")]
    public bool AllowClear { get; set; }

    [HtmlAttributeName("required")]
    public bool Required { get; set; }

    [HtmlAttributeName("disabled")]
    public bool Disabled { get; set; }

    [HtmlAttributeName("size")]
    public string Size { get; set; } = "md";

    [HtmlAttributeName("auto-submit")]
    public bool AutoSubmit { get; set; }

    [HtmlAttributeName("alpine-model")]
    public string? AlpineModel { get; set; }

    [HtmlAttributeName("aria-label")]
    public string? AriaLabel { get; set; }

    /// <summary>x-model.number karşılığı: seçilen değer modele sayı olarak yazılır.</summary>
    [HtmlAttributeName("model-number")]
    public bool ModelNumber { get; set; }

    /// <summary>Gizli inputun adı için Alpine ifadesi (x-for içindeki satırlarda, örn. Members[${mi}].TenantId).</summary>
    [HtmlAttributeName("alpine-name")]
    public string? AlpineName { get; set; }

    /// <summary>:disabled karşılığı Alpine ifadesi.</summary>
    [HtmlAttributeName("alpine-disabled")]
    public string? AlpineDisabled { get; set; }

    /// <summary>Seçenekleri sayfada Alpine ile üreten ifade: [{ value, label, disabled? }] döner.</summary>
    [HtmlAttributeName("alpine-items")]
    public string? AlpineItems { get; set; }

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    // Bağlanmayan attribute'lar (örn. x-on:change) bileşeni saran display:contents elemana taşınır; orada üst
    // Alpine kapsamında çalışır ve gizli inputtan kabarcıklanan change olayını alır ($event.target.value = seçilen değer).
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var vm = BuildViewModel();
        if (output.Attributes.Count > 0)
        {
            using var writer = new StringWriter();
            foreach (var attribute in output.Attributes)
            {
                writer.Write(' ');
                attribute.WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default);
            }
            vm = vm with { PassThroughAttributes = writer.ToString() };
            output.Attributes.Clear();
        }
        await RenderPartialAsync(output, "Uni/_UniSelect", vm);
    }

    public UniSelectViewModel BuildViewModel()
    {
        var list = Items?.ToList() ?? [];
        bool Exists(string candidate) => list.Any(i => string.Equals(i.Value, candidate, StringComparison.OrdinalIgnoreCase));
        var (effective, invalid) = ResolveModelStateValue(Name, Value, Exists);

        // Tarayıcı select'i gibi: listede olmayan değer placeholder varsa boş seçeneğe, yoksa ilk etkin seçeneğe düşer.
        if (invalid == null && !Exists(effective))
            effective = Placeholder != null ? string.Empty : list.FirstOrDefault(i => !i.Disabled)?.Value ?? string.Empty;
        else if (invalid == null)
            effective = list.First(i => string.Equals(i.Value, effective, StringComparison.OrdinalIgnoreCase)).Value;

        var showSearch = Search switch
        {
            "true" => true,
            "false" => false,
            _ => list.Count > AutoSearchThreshold
        };

        return new UniSelectViewModel
        {
            Name = Name,
            Id = Id,
            Value = effective,
            Placeholder = Placeholder,
            ShowSearch = showSearch,
            Required = Required,
            AriaLabel = AriaLabel,
            SearchPlaceholder = SearchPlaceholder,
            EmptyText = EmptyText,
            AllowClear = AllowClear,
            Disabled = Disabled,
            Compact = Size == "sm",
            AutoSubmit = AutoSubmit,
            AlpineModel = AlpineModel,
            WrapperClass = CssClass,
            InvalidAttemptedValue = invalid,
            Items = list,
            AlpineName = AlpineName,
            AlpineDisabled = AlpineDisabled,
            AlpineItems = AlpineItems,
            ModelNumber = ModelNumber
        };
    }
}

[HtmlTargetElement("uni-tree-select")]
public sealed class UniTreeSelectTagHelper(IHtmlHelper htmlHelper) : UniPartialTagHelperBase(htmlHelper)
{
    [HtmlAttributeName("name")]
    public string Name { get; set; } = string.Empty;

    [HtmlAttributeName("id")]
    public string? Id { get; set; }

    [HtmlAttributeName("items")]
    public IEnumerable<UniTreeItem>? Items { get; set; }

    [HtmlAttributeName("value")]
    public string? Value { get; set; }

    [HtmlAttributeName("placeholder")]
    public string Placeholder { get; set; } = "Alan seçin";

    [HtmlAttributeName("search-placeholder")]
    public string SearchPlaceholder { get; set; } = "Alan ara…";

    [HtmlAttributeName("empty-text")]
    public string EmptyText { get; set; } = "Eşleşen alan bulunamadı.";

    [HtmlAttributeName("allow-clear")]
    public bool AllowClear { get; set; }

    [HtmlAttributeName("disabled")]
    public bool Disabled { get; set; }

    [HtmlAttributeName("size")]
    public string Size { get; set; } = "md";

    [HtmlAttributeName("auto-submit")]
    public bool AutoSubmit { get; set; }

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var nodes = UniTreeBuilder.Build(Items);
        var (effective, invalid) = ResolveModelStateValue(
            Name,
            Value,
            attempted => nodes.Any(n => n.Selectable && string.Equals(n.Value, attempted, StringComparison.OrdinalIgnoreCase)));

        var vm = new UniTreeSelectViewModel
        {
            Name = Name,
            Id = Id,
            Value = effective,
            Placeholder = Placeholder,
            SearchPlaceholder = SearchPlaceholder,
            EmptyText = EmptyText,
            AllowClear = AllowClear,
            Disabled = Disabled,
            Compact = Size == "sm",
            AutoSubmit = AutoSubmit,
            WrapperClass = CssClass,
            InvalidAttemptedValue = invalid,
            Nodes = nodes
        };

        await RenderPartialAsync(output, "Uni/_UniTreeSelect", vm);
    }
}

[HtmlTargetElement("uni-date-picker")]
public sealed class UniDatePickerTagHelper(IHtmlHelper htmlHelper) : UniPartialTagHelperBase(htmlHelper)
{
    [HtmlAttributeName("name")]
    public string Name { get; set; } = string.Empty;

    [HtmlAttributeName("value")]
    public string? Value { get; set; }

    [HtmlAttributeName("mode")]
    public string Mode { get; set; } = "date";

    [HtmlAttributeName("field")]
    public string? Field { get; set; }

    [HtmlAttributeName("placeholder")]
    public string? Placeholder { get; set; }

    [HtmlAttributeName("compact")]
    public bool Compact { get; set; }

    [HtmlAttributeName("align")]
    public string Align { get; set; } = "left";

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var vm = new UniDatePickerViewModel
        {
            Name = Name,
            Value = Value ?? string.Empty,
            Mode = Mode,
            Field = string.IsNullOrWhiteSpace(Field) ? Name.ToLowerInvariant() : Field!,
            Placeholder = Placeholder,
            Compact = Compact,
            Align = Align,
            WrapperClass = CssClass
        };

        await RenderPartialAsync(output, "Uni/_UniDatePicker", vm);
    }
}

[HtmlTargetElement("uni-pagination")]
public sealed class UniPaginationTagHelper(IHtmlHelper htmlHelper) : UniPartialTagHelperBase(htmlHelper)
{
    [HtmlAttributeName("model")]
    public PaginationModel? Model { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
        => await RenderPartialAsync(output, "Uni/_UniPagination", Model);
}

[HtmlTargetElement("uni-scope-tree")]
public sealed class UniScopeTreeTagHelper(IHtmlHelper htmlHelper) : UniPartialTagHelperBase(htmlHelper)
{
    [HtmlAttributeName("model")]
    public SpaceScopeTreeViewModel? Model { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
        => await RenderPartialAsync(output, "Uni/_UniScopeTree", Model);
}

[HtmlTargetElement("uni-tenant-scope")]
public sealed class UniTenantScopeTagHelper(IHtmlHelper htmlHelper) : UniPartialTagHelperBase(htmlHelper)
{
    [HtmlAttributeName("model")]
    public TenantUserEditViewModel? Model { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
        => await RenderPartialAsync(output, "Uni/_UniTenantScope", Model);
}

[HtmlTargetElement("uni-permission-tree")]
public sealed class UniPermissionTreeTagHelper(IHtmlHelper htmlHelper) : UniPartialTagHelperBase(htmlHelper)
{
    [HtmlAttributeName("model")]
    public TreePickerViewModel? Model { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
        => await RenderPartialAsync(output, "Uni/_UniPermissionTree", Model);
}

[HtmlTargetElement("uni-confirm-dialog")]
public sealed class UniConfirmDialogTagHelper(IHtmlHelper htmlHelper) : UniPartialTagHelperBase(htmlHelper)
{
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
        => await RenderPartialAsync(output, "_ConfirmDialog", null);
}

[HtmlTargetElement("uni-document-panel")]
public sealed class UniDocumentPanelTagHelper(IHtmlHelper htmlHelper) : UniPartialTagHelperBase(htmlHelper)
{
    [HtmlAttributeName("model")]
    public DocumentPanelViewModel? Model { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
        => await RenderPartialAsync(output, "_DocumentPanel", Model);
}

/// <summary>
/// Projedeki tek alan ağacı seçicisi. Statik kipte düğümler items ile gelir ve bileşen gizli input(lar)ı yazar
/// (multiple ile çoklu). embedded kipinde durum çevreleyen Alpine kapsamındaki window.uniSpaceTreeSelect
/// karışımındadır (sözleşme formu: kökler tarih/kiracıya göre sunucudan yüklenir, seçilemeyen alanlar gizlenir).
/// Genel ağaçlar (alan dışı) için uni-tree-select kullanılır.
/// </summary>
[HtmlTargetElement("uni-space-tree-select")]
public sealed class UniSpaceTreeSelectTagHelper(IHtmlHelper htmlHelper) : UniPartialTagHelperBase(htmlHelper)
{
    [HtmlAttributeName("name")]
    public string Name { get; set; } = string.Empty;

    [HtmlAttributeName("id")]
    public string? Id { get; set; }

    [HtmlAttributeName("items")]
    public IEnumerable<UniTreeItem>? Items { get; set; }

    [HtmlAttributeName("value")]
    public string? Value { get; set; }

    [HtmlAttributeName("values")]
    public IEnumerable<string>? Values { get; set; }

    [HtmlAttributeName("placeholder")]
    public string Placeholder { get; set; } = "Alan seçin";

    [HtmlAttributeName("search-placeholder")]
    public string SearchPlaceholder { get; set; } = "Alan ara…";

    [HtmlAttributeName("empty-text")]
    public string EmptyText { get; set; } = "Eşleşen alan bulunamadı.";

    [HtmlAttributeName("multiple")]
    public bool Multiple { get; set; }

    [HtmlAttributeName("allow-clear")]
    public bool AllowClear { get; set; }

    [HtmlAttributeName("auto-submit")]
    public bool AutoSubmit { get; set; }

    [HtmlAttributeName("disabled")]
    public bool Disabled { get; set; }

    [HtmlAttributeName("readonly")]
    public bool ReadOnly { get; set; }

    [HtmlAttributeName("size")]
    public string Size { get; set; } = "md";

    [HtmlAttributeName("embedded")]
    public bool Embedded { get; set; }

    [HtmlAttributeName("inline")]
    public bool Inline { get; set; }

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        IReadOnlyList<UniTreeFlatNode> nodes = Embedded ? [] : UniTreeBuilder.Build(Items);
        IReadOnlyList<string> values;
        string? invalid = null;
        if (Multiple)
        {
            values = (Values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).ToList();
        }
        else
        {
            var (effective, attempted) = ResolveModelStateValue(
                Name,
                Value,
                candidate => nodes.Any(n => n.Selectable && string.Equals(n.Value, candidate, StringComparison.OrdinalIgnoreCase)));
            values = string.IsNullOrEmpty(effective) ? [] : [effective];
            invalid = attempted;
        }

        var vm = new UniSpaceTreeSelectViewModel
        {
            Name = Name,
            Id = Id,
            Values = values,
            Placeholder = Placeholder,
            SearchPlaceholder = SearchPlaceholder,
            EmptyText = EmptyText,
            Multiple = Multiple,
            AllowClear = AllowClear,
            AutoSubmit = AutoSubmit,
            Disabled = Disabled,
            ReadOnly = ReadOnly,
            Compact = Size == "sm",
            Embedded = Embedded,
            Inline = Inline || Embedded,
            WrapperClass = CssClass,
            InvalidAttemptedValue = invalid,
            Nodes = nodes
        };

        await RenderPartialAsync(output, "Uni/_UniSpaceTreeSelect", vm);
    }
}
