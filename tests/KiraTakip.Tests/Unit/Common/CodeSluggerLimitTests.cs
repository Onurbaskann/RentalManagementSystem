using KiraTakip.Helpers;
using KiraTakip.Infrastructure.Exceptions;

namespace KiraTakip.Tests;

public class CodeSluggerLimitTests
{
    [Theory]
    [InlineData("Ofis Kira Bedeli", 50, "OFIS_KIRA_BEDELI")]
    [InlineData("Ofis Kira Bedeli", 16, "OFIS_KIRA_BEDELI")]
    [InlineData("Ofis Kira Bedeli", 9, "OFIS_KIRA")]
    [InlineData("Ofis Kira Bedeli", 10, "OFIS_KIRA")]
    [InlineData("!!!", 50, "")]
    public void ToCode_WithLimit_TruncatesSafely(string input, int max, string expected)
        => Assert.Equal(expected, CodeSlugger.ToCode(input, max));

    [Fact]
    public void ToCode_WithLimit_BelowLimit_SameAsUnlimited()
    {
        const string name = "Kiracı Kategorisi 1";
        Assert.Equal(CodeSlugger.ToCode(name), CodeSlugger.ToCode(name, 50));
    }

    [Fact]
    public void ToRequiredCode_SymbolOnly_ThrowsFieldError()
    {
        var exception = Assert.Throws<BusinessValidationException>(
            () => CodeSlugger.ToRequiredCode("*** ---", 50, "Name", "X.NameProducesEmptyCode"));
        Assert.Equal("Name", exception.Field);
        Assert.Equal("X.NameProducesEmptyCode", exception.Code);
    }

    [Fact]
    public void ToRequiredCode_ValidName_ReturnsCode()
        => Assert.Equal("OFIS", CodeSlugger.ToRequiredCode("Ofis", 50, "Name", "X.NameProducesEmptyCode"));
}
