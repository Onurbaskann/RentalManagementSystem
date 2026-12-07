using Microsoft.AspNetCore.Razor.TagHelpers;

namespace KiraTakip.Web.TagHelpers;

/// <summary>
/// Disables browser (HTML5) validation on every form; validation errors come from the server.
/// </summary>
[HtmlTargetElement("form")]
public class FormNoValidateTagHelper : TagHelper
{
    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (!output.Attributes.ContainsName("novalidate"))
            output.Attributes.Add(new TagHelperAttribute("novalidate", null, HtmlAttributeValueStyle.Minimized));
    }
}
