using KiraTakip.Web.TagHelpers;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace KiraTakip.Tests;

public class FormNoValidateTagHelperTests
{
    private static TagHelperOutput Run(TagHelperAttributeList attributes)
    {
        var context = new TagHelperContext(new TagHelperAttributeList(), new Dictionary<object, object>(), "t");
        var output = new TagHelperOutput("form", attributes,
            (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));
        new FormNoValidateTagHelper().Process(context, output);
        return output;
    }

    [Fact]
    public void Process_AddsNoValidateToForm()
    {
        var output = Run([new TagHelperAttribute("method", "post")]);

        Assert.True(output.Attributes.ContainsName("novalidate"));
        Assert.Equal("post", output.Attributes["method"].Value);
    }

    [Fact]
    public void Process_DoesNotDuplicateExistingNoValidate()
    {
        var output = Run([new TagHelperAttribute("novalidate")]);

        Assert.Single(output.Attributes, a => a.Name == "novalidate");
    }
}
