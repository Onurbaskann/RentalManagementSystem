using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace KiraTakip.Web.TagHelpers.Uni;

internal static class UniHtml
{
    public static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);
}

[HtmlTargetElement("uni-page-header")]
public sealed class UniPageHeaderTagHelper : TagHelper
{
    [HtmlAttributeName("title")]
    public string Title { get; set; } = string.Empty;

    [HtmlAttributeName("subtitle")]
    public string? Subtitle { get; set; }

    [HtmlAttributeName("back-url")]
    public string? BackUrl { get; set; }

    [HtmlAttributeName("back-text")]
    public string? BackText { get; set; }

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var child = await output.GetChildContentAsync();
        var childHtml = child.GetContent().Trim();
        var enc = UniHtml.Encoder;

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        var baseClass = childHtml.Length > 0
            ? "page-header flex items-start justify-between gap-3 flex-wrap"
            : "page-header";
        output.Attributes.SetAttribute("class", string.IsNullOrWhiteSpace(CssClass) ? baseClass : $"{baseClass} {CssClass}");

        var sb = new StringBuilder();
        sb.Append("<div>");
        if (!string.IsNullOrWhiteSpace(BackUrl))
        {
            var label = string.IsNullOrWhiteSpace(BackText) ? "Geri" : BackText!;
            sb.Append("<a href=\"").Append(enc.Encode(BackUrl!)).Append("\" class=\"text-[12.5px] text-muted no-underline inline-flex items-center gap-1 mb-2 hover:text-primary transition-colors\">");
            sb.Append("<svg width=\"14\" height=\"14\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" aria-hidden=\"true\"><path d=\"m15 18-6-6 6-6\" /></svg>");
            sb.Append(enc.Encode(label));
            sb.Append("</a>");
        }
        sb.Append("<div class=\"page-title\">").Append(enc.Encode(Title)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(Subtitle))
        {
            sb.Append("<div class=\"page-subtitle\">").Append(enc.Encode(Subtitle!)).Append("</div>");
        }
        sb.Append("</div>");

        if (childHtml.Length > 0)
        {
            sb.Append("<div class=\"flex items-center gap-2 flex-wrap justify-end\">").Append(childHtml).Append("</div>");
        }

        output.Content.SetHtmlContent(sb.ToString());
    }
}

[HtmlTargetElement("uni-modal")]
public sealed class UniModalTagHelper : TagHelper
{
    [HtmlAttributeName("open")]
    public string Open { get; set; } = "open";

    [HtmlAttributeName("title")]
    public string Title { get; set; } = string.Empty;

    [HtmlAttributeName("subtitle")]
    public string? Subtitle { get; set; }

    [HtmlAttributeName("size")]
    public string Size { get; set; } = "md";

    [HtmlAttributeName("close-on-backdrop")]
    public bool CloseOnBackdrop { get; set; } = true;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var child = await output.GetChildContentAsync();
        var enc = UniHtml.Encoder;
        var sizeClass = Size switch
        {
            "sm" => "uni-modal-sm",
            "lg" => "uni-modal-lg",
            "xl" => "uni-modal-xl",
            _ => "uni-modal-md"
        };

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "uni-modal-overlay");
        output.Attributes.SetAttribute("x-show", Open);
        output.Attributes.SetAttribute("x-cloak", "");
        output.Attributes.SetAttribute("x-on:keydown.escape.window", $"{Open} = false");
        output.Attributes.SetAttribute("role", "dialog");
        output.Attributes.SetAttribute("aria-modal", "true");

        var sb = new StringBuilder();
        if (CloseOnBackdrop)
            sb.Append($"<div class=\"uni-modal-backdrop\" x-on:click=\"{enc.Encode(Open)} = false\"></div>");
        else
            sb.Append("<div class=\"uni-modal-backdrop\"></div>");

        sb.Append($"<div class=\"uni-modal-panel {sizeClass}\">");
        sb.Append("<div class=\"uni-modal-header\"><div>");
        sb.Append("<div class=\"uni-modal-title\">").Append(enc.Encode(Title)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(Subtitle))
        {
            sb.Append("<div class=\"uni-modal-subtitle\">").Append(enc.Encode(Subtitle!)).Append("</div>");
        }
        sb.Append("</div>");
        sb.Append($"<button type=\"button\" class=\"uni-modal-close\" aria-label=\"Kapat\" x-on:click=\"{enc.Encode(Open)} = false\">");
        sb.Append("<svg width=\"16\" height=\"16\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2.2\" aria-hidden=\"true\"><line x1=\"18\" y1=\"6\" x2=\"6\" y2=\"18\" /><line x1=\"6\" y1=\"6\" x2=\"18\" y2=\"18\" /></svg>");
        sb.Append("</button></div>");
        sb.Append("<div class=\"uni-modal-body\">").Append(child.GetContent()).Append("</div>");
        sb.Append("</div>");

        output.Content.SetHtmlContent(sb.ToString());
    }
}

[HtmlTargetElement("uni-alert")]
public sealed class UniAlertTagHelper : TagHelper
{
    [HtmlAttributeName("variant")]
    public string Variant { get; set; } = "info";

    [HtmlAttributeName("title")]
    public string? Title { get; set; }

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var child = await output.GetChildContentAsync();
        var enc = UniHtml.Encoder;
        var (toneClass, iconSvg) = Variant switch
        {
            "warning" => ("uni-alert-warning", "<svg class=\"uni-alert-icon\" width=\"16\" height=\"16\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" aria-hidden=\"true\"><path d=\"m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3Z\" /><line x1=\"12\" y1=\"9\" x2=\"12\" y2=\"13\" /><line x1=\"12\" y1=\"17\" x2=\"12.01\" y2=\"17\" /></svg>"),
            "danger" => ("uni-alert-danger", "<svg class=\"uni-alert-icon\" width=\"16\" height=\"16\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" aria-hidden=\"true\"><circle cx=\"12\" cy=\"12\" r=\"10\" /><line x1=\"12\" y1=\"8\" x2=\"12\" y2=\"12\" /><line x1=\"12\" y1=\"16\" x2=\"12.01\" y2=\"16\" /></svg>"),
            "success" => ("uni-alert-success", "<svg class=\"uni-alert-icon\" width=\"16\" height=\"16\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" aria-hidden=\"true\"><path d=\"M22 11.08V12a10 10 0 1 1-5.93-9.14\" /><polyline points=\"22 4 12 14.01 9 11.01\" /></svg>"),
            _ => ("uni-alert-info", "<svg class=\"uni-alert-icon\" width=\"16\" height=\"16\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" aria-hidden=\"true\"><circle cx=\"12\" cy=\"12\" r=\"10\" /><line x1=\"12\" y1=\"16\" x2=\"12\" y2=\"12\" /><line x1=\"12\" y1=\"8\" x2=\"12.01\" y2=\"8\" /></svg>")
        };

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        var cls = string.IsNullOrWhiteSpace(CssClass) ? $"uni-alert {toneClass}" : $"uni-alert {toneClass} {CssClass}";
        output.Attributes.SetAttribute("class", cls);

        var sb = new StringBuilder();
        sb.Append(iconSvg);
        sb.Append("<div class=\"flex-1 min-w-0\">");
        if (!string.IsNullOrWhiteSpace(Title))
        {
            sb.Append("<div class=\"font-bold mb-0.5\">").Append(enc.Encode(Title!)).Append("</div>");
        }
        sb.Append(child.GetContent());
        sb.Append("</div>");

        output.Content.SetHtmlContent(sb.ToString());
    }
}

[HtmlTargetElement("uni-empty-state")]
public sealed class UniEmptyStateTagHelper : TagHelper
{
    [HtmlAttributeName("icon")]
    public string Icon { get; set; } = "inbox";

    [HtmlAttributeName("message")]
    public string Message { get; set; } = "Kayıt bulunamadı.";

    [HtmlAttributeName("description")]
    public string? Description { get; set; }

    [HtmlAttributeName("compact")]
    public bool Compact { get; set; }

    [HtmlAttributeName("colspan")]
    public int? ColSpan { get; set; }

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var child = await output.GetChildContentAsync();
        var childHtml = child.GetContent().Trim();
        var enc = UniHtml.Encoder;
        var size = Compact ? "22" : "28";
        var svg = Icon switch
        {
            "search" => $"<svg class=\"opacity-35\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\" aria-hidden=\"true\"><circle cx=\"11\" cy=\"11\" r=\"8\" /><path d=\"m21 21-4.35-4.35\" /></svg>",
            "building" => $"<svg class=\"opacity-35\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\" aria-hidden=\"true\"><path d=\"M3 21h18\" /><path d=\"M5 21V7l7-4 7 4v14\" /><path d=\"M9 9h1\" /><path d=\"M14 9h1\" /><path d=\"M9 13h1\" /><path d=\"M14 13h1\" /></svg>",
            "file" => $"<svg class=\"opacity-35\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\" aria-hidden=\"true\"><path d=\"M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z\" /><polyline points=\"14 2 14 8 20 8\" /><line x1=\"16\" y1=\"13\" x2=\"8\" y2=\"13\" /><line x1=\"16\" y1=\"17\" x2=\"8\" y2=\"17\" /></svg>",
            "calendar" => $"<svg class=\"opacity-35\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\" aria-hidden=\"true\"><rect x=\"3\" y=\"4\" width=\"18\" height=\"18\" rx=\"2\" /><line x1=\"16\" y1=\"2\" x2=\"16\" y2=\"6\" /><line x1=\"8\" y1=\"2\" x2=\"8\" y2=\"6\" /><line x1=\"3\" y1=\"10\" x2=\"21\" y2=\"10\" /></svg>",
            "clock" => $"<svg class=\"opacity-35\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\" aria-hidden=\"true\"><circle cx=\"12\" cy=\"12\" r=\"10\" /><polyline points=\"12 6 12 12 16 14\" /></svg>",
            "sliders" => $"<svg class=\"opacity-35\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\" aria-hidden=\"true\"><line x1=\"4\" y1=\"21\" x2=\"4\" y2=\"14\" /><line x1=\"4\" y1=\"10\" x2=\"4\" y2=\"3\" /><line x1=\"12\" y1=\"21\" x2=\"12\" y2=\"12\" /><line x1=\"12\" y1=\"8\" x2=\"12\" y2=\"3\" /><line x1=\"20\" y1=\"21\" x2=\"20\" y2=\"16\" /><line x1=\"20\" y1=\"12\" x2=\"20\" y2=\"3\" /><line x1=\"1\" y1=\"14\" x2=\"7\" y2=\"14\" /><line x1=\"9\" y1=\"8\" x2=\"15\" y2=\"8\" /><line x1=\"17\" y1=\"16\" x2=\"23\" y2=\"16\" /></svg>",
            "users" => $"<svg class=\"opacity-35\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\" aria-hidden=\"true\"><path d=\"M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2\" /><circle cx=\"9\" cy=\"7\" r=\"4\" /><path d=\"M22 21v-2a4 4 0 0 0-3-3.87\" /><path d=\"M16 3.13a4 4 0 0 1 0 7.75\" /></svg>",
            _ => $"<svg class=\"opacity-35\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\" aria-hidden=\"true\"><rect x=\"3\" y=\"3\" width=\"7\" height=\"7\" rx=\"1\" /><rect x=\"14\" y=\"3\" width=\"7\" height=\"7\" rx=\"1\" /><rect x=\"3\" y=\"14\" width=\"7\" height=\"7\" rx=\"1\" /><rect x=\"14\" y=\"14\" width=\"7\" height=\"7\" rx=\"1\" /></svg>"
        };

        var innerClass = Compact ? "empty-state empty-state-compact" : "empty-state";
        if (!string.IsNullOrWhiteSpace(CssClass))
            innerClass = $"{innerClass} {CssClass}";

        var inner = new StringBuilder();
        inner.Append($"<div class=\"{enc.Encode(innerClass)}\">");
        inner.Append(svg);
        inner.Append("<div class=\"text-sm\">").Append(enc.Encode(Message)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(Description))
            inner.Append("<div class=\"text-xs text-muted\">").Append(enc.Encode(Description!)).Append("</div>");
        if (childHtml.Length > 0)
            inner.Append("<div class=\"mt-1\">").Append(childHtml).Append("</div>");
        inner.Append("</div>");

        if (ColSpan is > 0)
        {
            output.TagName = "tr";
            output.TagMode = TagMode.StartTagAndEndTag;
            output.Content.SetHtmlContent($"<td colspan=\"{ColSpan.Value}\">{inner}</td>");
        }
        else
        {
            output.TagName = null;
            output.Content.SetHtmlContent(inner.ToString());
        }
    }
}

[HtmlTargetElement("uni-action-menu")]
public sealed class UniActionMenuTagHelper : TagHelper
{
    [HtmlAttributeName("label")]
    public string Label { get; set; } = "İşlemler";

    [HtmlAttributeName("align")]
    public string Align { get; set; } = "right";

    [HtmlAttributeName("width-class")]
    public string WidthClass { get; set; } = "w-48";

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var child = await output.GetChildContentAsync();
        var enc = UniHtml.Encoder;
        var posClass = Align == "left" ? "left-0" : "right-0";

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "relative");
        output.Attributes.SetAttribute("x-data", "{ open: false }");
        output.Attributes.SetAttribute("x-on:click.outside", "open = false");
        output.Attributes.SetAttribute("x-on:keydown.escape.window", "open = false");
        output.Attributes.SetAttribute("data-stop", "");

        var sb = new StringBuilder();
        sb.Append("<button type=\"button\" class=\"btn btn-secondary\" x-on:click=\"open = !open\" x-bind:aria-expanded=\"open\" aria-haspopup=\"true\">");
        sb.Append(enc.Encode(Label));
        sb.Append("<svg width=\"13\" height=\"13\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2.2\" class=\"transition-transform duration-150\" x-bind:class=\"open ? 'rotate-180' : ''\" aria-hidden=\"true\"><path d=\"m6 9 6 6 6-6\" /></svg>");
        sb.Append("</button>");
        sb.Append($"<div x-show=\"open\" x-cloak class=\"absolute {posClass} mt-1 {enc.Encode(WidthClass)} dropdown-panel z-30 py-1\">");
        sb.Append(child.GetContent());
        sb.Append("</div>");

        output.Content.SetHtmlContent(sb.ToString());
    }
}

[HtmlTargetElement("uni-badge")]
public sealed class UniBadgeTagHelper : TagHelper
{
    [HtmlAttributeName("tone")]
    public string Tone { get; set; } = "neutral";

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var toneClass = Tone switch
        {
            "success" => "badge-kirali",
            "warning" => "badge-surek",
            "danger" => "badge-gecmis",
            "info" => "badge-bireysel",
            "corporate" => "badge-kurumsal",
            _ => "badge-bos"
        };

        output.TagName = "span";
        output.TagMode = TagMode.StartTagAndEndTag;
        var cls = string.IsNullOrWhiteSpace(CssClass) ? $"badge {toneClass}" : $"badge {toneClass} {CssClass}";
        output.Attributes.SetAttribute("class", cls);
    }
}

[HtmlTargetElement("uni-icon-btn")]
public sealed class UniIconBtnTagHelper : TagHelper
{
    [HtmlAttributeName("href")]
    public string? Href { get; set; }

    [HtmlAttributeName("tip")]
    public string? Tip { get; set; }

    [HtmlAttributeName("size")]
    public string Size { get; set; } = "md";

    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var isLink = !string.IsNullOrWhiteSpace(Href);
        output.TagName = isLink ? "a" : "button";
        output.TagMode = TagMode.StartTagAndEndTag;

        if (isLink)
            output.Attributes.SetAttribute("href", Href);
        else if (!output.Attributes.ContainsName("type"))
            output.Attributes.SetAttribute("type", "button");

        var baseClass = Size == "xs" ? "icon-btn icon-btn-xs" : "icon-btn";
        output.Attributes.SetAttribute("class", string.IsNullOrWhiteSpace(CssClass) ? baseClass : $"{baseClass} {CssClass}");
        output.Attributes.SetAttribute("data-stop", "");

        if (!string.IsNullOrWhiteSpace(Tip))
        {
            output.Attributes.SetAttribute("data-tip", Tip);
            output.Attributes.SetAttribute("aria-label", Tip);
        }
    }
}
