using KiraTakip.ExcelAktarim.Desis;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public class DesisCommandTests
{
    private static (DesisCommandOptions? Options, string? Error) Parse(params string[] args)
        => DesisCommand.Parse(DesisCommand.ParseArguments(args));

    [Fact]
    public void Parse_InAndOut_ReturnsOptions()
    {
        var (options, error) = Parse("--in", "paket", "--out", "cikti");

        Assert.Null(error);
        Assert.Equal("paket", options!.In);
        Assert.Equal("cikti", options.Out);
        Assert.Null(options.OnlyContracts);
        Assert.False(options.IsRetry);
    }

    [Fact]
    public void Parse_OnlyContracts_IsRetryWithList()
    {
        var (options, error) = Parse("--in", "paket", "--out", "cikti", "--yalniz-sozlesme", "12,45");

        Assert.Null(error);
        Assert.True(options!.IsRetry);
        Assert.Equal(new[] { 12, 45 }, options.OnlyContracts);
    }

    [Theory]
    [InlineData("--out", "cikti")]
    [InlineData("--in", "paket")]
    public void Parse_MissingRequired_Fails(string option, string value)
    {
        var (options, error) = Parse(option, value);

        Assert.Null(options);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("--clear-domain")]
    [InlineData("--onay")]
    public void Parse_DestructiveOptions_Rejected(string flag)
    {
        var (options, error) = Parse("--in", "paket", "--out", "cikti", flag, "EVET");

        Assert.Null(options);
        Assert.Contains(flag, error);
    }

    [Fact]
    public void Parse_OnlyContractsWithoutValue_Fails()
    {
        var (options, error) = Parse("--in", "paket", "--out", "cikti", "--yalniz-sozlesme");

        Assert.Null(options);
        Assert.NotNull(error);
    }

    [Fact]
    public void ParseContractList_TrimsAndDeduplicates()
    {
        Assert.Equal(new[] { 12, 45 }, DesisCommand.ParseContractList(" 12 , 45 ,12"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12,x")]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("12,,45")]
    public void ParseContractList_Invalid_ReturnsNull(string text)
    {
        Assert.Null(DesisCommand.ParseContractList(text));
    }
}
