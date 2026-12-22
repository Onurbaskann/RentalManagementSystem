namespace KiraTakip.Domain.Charges;

public static class ChargeDueDatePolicy
{
    public static DateTime Calculate(DateTime periodStartDate, DateTime leaseStartDate, int graceDays)
        => (periodStartDate > leaseStartDate ? periodStartDate : leaseStartDate).AddDays(graceDays);
}
