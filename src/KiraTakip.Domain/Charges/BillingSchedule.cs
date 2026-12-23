using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Charges;

public readonly record struct BillingSchedule(int Months, bool AnchoredMonthly)
{
    public bool IsCalendarMonthly => Months <= 1 && !AnchoredMonthly;

    public static BillingSchedule From(BillingPeriod period, bool anchoredMonthlySetting)
        => new((int)period, anchoredMonthlySetting && period == BillingPeriod.Monthly);
}
