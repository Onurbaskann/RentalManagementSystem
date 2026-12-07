using KiraTakip.Models.Settings;

namespace KiraTakip.Tests;

public class SystemSettingBooleanNormalizationTests
{
    private static readonly SystemSettingDefinition OnlinePaymentDefinition =
        SystemSettingDefinitions.Find(SystemSettingDefinitions.Payment.OnlinePaymentEnabled)!;

    [Fact]
    public void OnlinePaymentEnabled_ShouldBeEditableBooleanDefaultingToTrue()
    {
        Assert.NotNull(OnlinePaymentDefinition);
        Assert.Equal(SystemSettingInputKind.Boolean, OnlinePaymentDefinition.InputKind);
        Assert.True(OnlinePaymentDefinition.IsEditable);
        Assert.Equal(SystemSettingDefinitions.BooleanTrue, OnlinePaymentDefinition.DefaultValue);
    }

    [Theory]
    [InlineData("true", "true")]
    [InlineData(" True ", "true")]
    [InlineData("FALSE", "false")]
    [InlineData("false", "false")]
    public void TryNormalizeValue_ShouldNormalizeBoolean(string input, string expected)
    {
        var ok = SystemSettingDefinitions.TryNormalizeValue(OnlinePaymentDefinition, input, out var normalized, out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("evet")]
    [InlineData("1")]
    public void TryNormalizeValue_ShouldRejectInvalidBoolean(string? input)
    {
        var ok = SystemSettingDefinitions.TryNormalizeValue(OnlinePaymentDefinition, input, out _, out var error);

        Assert.False(ok);
        Assert.Equal("Evet veya Hayır seçilmelidir.", error);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void CreateOperationalPolicy_ShouldParseOnlinePaymentEnabled(string value, bool expected)
    {
        var values = DefaultValues();
        values[SystemSettingDefinitions.Payment.OnlinePaymentEnabled] = value;

        var policy = SystemSettingDefinitions.CreateOperationalPolicy(values);

        Assert.Equal(expected, policy.OnlinePaymentEnabled);
    }

    [Fact]
    public void CreateOperationalPolicy_ShouldFailWhenOnlinePaymentSettingIsMissing()
    {
        var values = DefaultValues();
        values.Remove(SystemSettingDefinitions.Payment.OnlinePaymentEnabled);

        var exception = Assert.Throws<InvalidOperationException>(
            () => SystemSettingDefinitions.CreateOperationalPolicy(values));
        Assert.Contains(SystemSettingDefinitions.Payment.OnlinePaymentEnabled, exception.Message);
    }

    [Fact]
    public void CreateOperationalPolicy_ShouldRejectInvalidOnlinePaymentSetting()
    {
        var values = DefaultValues();
        values[SystemSettingDefinitions.Payment.OnlinePaymentEnabled] = "belki";

        Assert.Throws<InvalidOperationException>(
            () => SystemSettingDefinitions.CreateOperationalPolicy(values));
    }

    private static Dictionary<string, string> DefaultValues()
        => SystemSettingDefinitions.All.ToDictionary(
            definition => definition.Key,
            definition => definition.DefaultValue,
            StringComparer.OrdinalIgnoreCase);
}
