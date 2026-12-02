using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests.Unit.Charges;

public sealed class ChargeLineItemDtoTests
{
    private static ChargeLineItemDto Item(LineItemSourceType source, int detailCount)
        => new()
        {
            SourceType = source,
            Details = Enumerable.Range(1, detailCount).Select(id => new ChargeLineItemDetailDto { Id = id }).ToList()
        };

    [Theory]
    [InlineData(LineItemSourceType.ManualInput, 1, true)]
    [InlineData(LineItemSourceType.ManualInput, 2, false)]
    [InlineData(LineItemSourceType.ManualInput, 0, false)]
    [InlineData(LineItemSourceType.SpaceRate, 1, false)]
    [InlineData(LineItemSourceType.RateSchedule, 1, false)]
    public void ShowsSingleArea_OnlyForManualLineWithOneDetail(LineItemSourceType source, int detailCount, bool expected)
        => Assert.Equal(expected, Item(source, detailCount).ShowsSingleArea);
}
