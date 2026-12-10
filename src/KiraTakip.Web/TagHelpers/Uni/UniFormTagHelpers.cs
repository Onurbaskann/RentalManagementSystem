using System.Text;
using System.Text.Encodings.Web;
using KiraTakip.Web.Authorization;
using KiraTakip.Web.Models.Uni;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace KiraTakip.Web.TagHelpers.Uni;

[HtmlTargetElement("uni-field")]
public sealed class UniFieldTagHelper : TagHelper
{
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    [HtmlAttributeName("label")]
    public string Label { get; set; } = string.Empty;

    [HtmlAttributeName("name")]
    public string? Name { get; set; }

    [HtmlAttributeName("for-id")]
    public string? ForId { get; set; }

    [HtmlAttributeName("required")]
    public bool Required { get; set; }

    [HtmlAttributeName("hint")]
    public string? Hint { get; set; }

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var child = await output.GetChildContentAsync();
        var enc = UniHtml.Encoder;

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        var cls = string.IsNullOrWhiteSpace(CssClass) ? "form-group" : $"form-group {CssClass}";
        output.Attributes.SetAttribute("class", cls);

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(Label))
        {
            if (!string.IsNullOrWhiteSpace(ForId))
                sb.Append("<label class=\"form-label\" for=\"").Append(enc.Encode(ForId!)).Append("\">");
            else
                sb.Append("<label class=\"form-label\">");

            sb.Append(enc.Encode(Label));
            if (Required)
                sb.Append(" <span class=\"text-danger\">*</span>");
            sb.Append("</label>");
        }

        sb.Append(child.GetContent());

        if (!string.IsNullOrWhiteSpace(Hint))
        {
            sb.Append("<p class=\"form-hint\">").Append(enc.Encode(Hint!)).Append("</p>");
        }

        if (!string.IsNullOrWhiteSpace(Name)
            && ViewContext?.ViewData?.ModelState != null
            && ViewContext.ViewData.ModelState.TryGetValue(Name!, out var entry)
            && entry.Errors.Count > 0)
        {
            var err = entry.Errors[0].ErrorMessage;
            if (!string.IsNullOrWhiteSpace(err))
                sb.Append("<span class=\"form-error block\">").Append(enc.Encode(err)).Append("</span>");
        }

        output.Content.SetHtmlContent(sb.ToString());
    }
}

[HtmlTargetElement("uni-form-actions")]
public sealed class UniFormActionsTagHelper(ICurrentUserPermissionService permissionService) : TagHelper
{
    [HtmlAttributeName("cancel-url")]
    public string? CancelUrl { get; set; }

    [HtmlAttributeName("cancel-text")]
    public string CancelText { get; set; } = "Vazgeç";

    [HtmlAttributeName("submit-text")]
    public string? SubmitText { get; set; } = "Kaydet";

    [HtmlAttributeName("submit-variant")]
    public string SubmitVariant { get; set; } = "primary";

    [HtmlAttributeName("permission")]
    public string? Permission { get; set; }

    [HtmlAttributeName("sticky")]
    public bool Sticky { get; set; }

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var child = await output.GetChildContentAsync();
        var childHtml = child.GetContent().Trim();
        var enc = UniHtml.Encoder;

        var canSubmit = string.IsNullOrWhiteSpace(Permission)
            || await permissionService.HasPermissionAsync(Permission);

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;

        var baseClass = Sticky ? "property-form-actions" : "uni-form-actions";
        output.Attributes.SetAttribute("class", string.IsNullOrWhiteSpace(CssClass) ? baseClass : $"{baseClass} {CssClass}");

        var sb = new StringBuilder();
        if (Sticky)
            sb.Append("<div class=\"property-form-actions__submit\">");

        if (!string.IsNullOrWhiteSpace(CancelUrl))
        {
            sb.Append("<a href=\"").Append(enc.Encode(CancelUrl!)).Append("\" class=\"btn btn-secondary\">")
              .Append(enc.Encode(CancelText)).Append("</a>");
        }

        if (childHtml.Length > 0)
            sb.Append(childHtml);

        if (!string.IsNullOrWhiteSpace(SubmitText) && canSubmit)
        {
            var btnClass = SubmitVariant == "danger" ? "btn btn-danger" : "btn btn-primary";
            sb.Append($"<button type=\"submit\" class=\"{btnClass}\">").Append(enc.Encode(SubmitText!)).Append("</button>");
        }

        if (Sticky)
            sb.Append("</div>");

        output.Content.SetHtmlContent(sb.ToString());
    }
}

[HtmlTargetElement("uni-toolbar")]
public sealed class UniToolbarTagHelper : TagHelper
{
    [HtmlAttributeName("action")]
    public string? Action { get; set; }

    [HtmlAttributeName("search-name")]
    public string SearchName { get; set; } = "q";

    [HtmlAttributeName("search-value")]
    public string? SearchValue { get; set; }

    [HtmlAttributeName("placeholder")]
    public string Placeholder { get; set; } = "Ara…";

    [HtmlAttributeName("clear-url")]
    public string? ClearUrl { get; set; }

    [HtmlAttributeName("show-clear")]
    public bool? ShowClear { get; set; }

    [HtmlAttributeName("submit-text")]
    public string SubmitText { get; set; } = "Ara";

    [HtmlAttributeName("total")]
    public int? Total { get; set; }

    [HtmlAttributeName("total-label")]
    public string TotalLabel { get; set; } = "kayıt";

    [HtmlAttributeName("card")]
    public bool Card { get; set; }

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var child = await output.GetChildContentAsync();
        var childHtml = child.GetContent().Trim();
        var enc = UniHtml.Encoder;
        var isForm = !string.IsNullOrWhiteSpace(Action);

        output.TagName = isForm ? "form" : "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        if (isForm)
        {
            output.Attributes.SetAttribute("method", "get");
            output.Attributes.SetAttribute("action", Action);
        }

        var baseClass = Card ? "card p-3 mb-4 flex items-center gap-2.5 flex-wrap" : "table-toolbar";
        output.Attributes.SetAttribute("class", string.IsNullOrWhiteSpace(CssClass) ? baseClass : $"{baseClass} {CssClass}");

        var sb = new StringBuilder();
        sb.Append("<div class=\"relative w-full sm:max-w-xs\">");
        sb.Append("<svg class=\"pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-muted\" width=\"15\" height=\"15\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" aria-hidden=\"true\"><circle cx=\"11\" cy=\"11\" r=\"8\" /><path d=\"m21 21-4.35-4.35\" /></svg>");
        sb.Append($"<input type=\"search\" name=\"{enc.Encode(SearchName)}\" value=\"{enc.Encode(SearchValue ?? string.Empty)}\" class=\"form-control w-full pl-9\" placeholder=\"{enc.Encode(Placeholder)}\" />");
        sb.Append("</div>");

        if (childHtml.Length > 0)
            sb.Append(childHtml);

        if (isForm && !string.IsNullOrWhiteSpace(SubmitText))
            sb.Append($"<button type=\"submit\" class=\"btn btn-secondary\">{enc.Encode(SubmitText)}</button>");

        var shouldShowClear = ShowClear ?? !string.IsNullOrWhiteSpace(SearchValue);
        if (shouldShowClear && !string.IsNullOrWhiteSpace(ClearUrl))
            sb.Append($"<a href=\"{enc.Encode(ClearUrl!)}\" class=\"btn btn-secondary\">Temizle</a>");

        if (Total.HasValue)
            sb.Append($"<span class=\"ml-auto text-xs text-muted tabular-nums\"><strong>{Total.Value}</strong> {enc.Encode(TotalLabel)}</span>");

        output.Content.SetHtmlContent(sb.ToString());
    }
}

[HtmlTargetElement("uni-filter-tabs")]
public sealed class UniFilterTabsTagHelper : TagHelper
{
    [HtmlAttributeName("items")]
    public IEnumerable<UniFilterTab>? Items { get; set; }

    [HtmlAttributeName("active-value")]
    public string? ActiveValue { get; set; }

    [HtmlAttributeName("alpine-model")]
    public string? AlpineModel { get; set; }

    [HtmlAttributeName("aria-label")]
    public string AriaLabel { get; set; } = "Filtre";

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var enc = UniHtml.Encoder;
        var list = Items?.ToList() ?? [];

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("role", "group");
        output.Attributes.SetAttribute("aria-label", AriaLabel);
        var cls = string.IsNullOrWhiteSpace(CssClass) ? "segmented-group" : $"segmented-group {CssClass}";
        output.Attributes.SetAttribute("class", cls);

        var sb = new StringBuilder();
        foreach (var tab in list)
        {
            var labelText = tab.Count.HasValue ? $"{tab.Label} ({tab.Count.Value})" : tab.Label;
            if (!string.IsNullOrWhiteSpace(AlpineModel))
            {
                var safeVal = tab.Value.Replace("'", "\\'", StringComparison.Ordinal);
                sb.Append($"<button type=\"button\" class=\"segmented-pill\" x-on:click=\"{enc.Encode(AlpineModel!)} = '{safeVal}'\" x-bind:class=\"{enc.Encode(AlpineModel!)} === '{safeVal}' ? 'is-active' : ''\">")
                  .Append(enc.Encode(labelText)).Append("</button>");
            }
            else
            {
                var isActive = string.Equals(tab.Value, ActiveValue ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                var pillClass = isActive ? "segmented-pill is-active no-underline" : "segmented-pill no-underline";
                var href = tab.Href ?? "#";
                sb.Append($"<a href=\"{enc.Encode(href)}\" class=\"{pillClass}\">").Append(enc.Encode(labelText)).Append("</a>");
            }
        }

        output.Content.SetHtmlContent(sb.ToString());
    }
}
