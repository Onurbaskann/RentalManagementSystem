using KiraTakip.Authorization;
using KiraTakip.Domain.Tenants;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Identity;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Payments;
using KiraTakip.Repositories.Interfaces.Tenants;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Tenants;
using System.Globalization;
using KiraTakip.Models.Dtos.TenantPanel;

namespace KiraTakip.Services.Tenants;

public class TenantPanelService(
    ITenantRepository tenantRepository,
    IApplicationUserRepository applicationUserRepository,
    ILeaseRepository leaseRepository,
    IChargeRepository chargeRepository,
    IChargeLineItemRepository chargeLineItemRepository,
    IPaymentAllocationRepository paymentAllocationRepository,
    IPermissionScopeReader scopeReader,
    ICurrentUserContext currentUserContext,
    ICurrentUserPermissions currentUserPermissions) : ITenantPanelService
{
    public async Task<TenantPanelDashboardDto> GetDashboardAsync(GetTenantPanelDashboardInput input)
    {
        var userId = currentUserContext.UserId;
        var tenantId = currentUserContext.TenantId;
        Guard.Forbidden(
            string.IsNullOrWhiteSpace(userId) || tenantId == null,
            "Geçersiz işlem kullanıcısı.",
            "TENANT_PANEL_INVALID_ACTOR");

        var canViewLeases = await currentUserPermissions.HasPermissionAsync(PermissionCatalog.TenantPortal.Lease.Module);
        var canViewCharges = await currentUserPermissions.HasPermissionAsync(PermissionCatalog.TenantPortal.Charge.Module);
        var canViewPayments = await currentUserPermissions.HasPermissionAsync(PermissionCatalog.TenantPortal.Payment.Module);
        var scope = scopeReader.SpaceScope;

        var tenant = Guard.NotFound(
            await tenantRepository.GetDetailsAsync(tenantId!.Value),
            "Kiracı bulunamadı.",
            "TENANT_PANEL_TENANT_NOT_FOUND");

        var user = Guard.NotFound(
            await applicationUserRepository.GetUserByIdAndTenantIdAsync(
                userId!,
                tenantId.Value),
            "Kullanıcı bulunamadı.",
            "TENANT_PANEL_USER_NOT_FOUND");

        var activeLeaseCount = canViewLeases
            ? await leaseRepository.CountActiveByTenantAsync(
                tenantId.Value,
                input.Today,
                scope)
            : 0;

        var chargeData = canViewCharges || canViewPayments
            ? await chargeRepository.GetTenantPanelDataAsync(
                new GetTenantPanelChargeDataInput(
                    tenantId.Value,
                    input.Today,
                    IncludeDebtData: canViewCharges,
                    IncludeMonthlyExpected: canViewPayments),
                scope)
            : new TenantPanelChargeDataDto(0m, 0, 0m, 0, 0m, [], [], []);

        var debtTypeDistribution = canViewCharges
            ? await chargeLineItemRepository.GetTenantDebtDistributionAsync(
                tenantId.Value,
                scope)
            : [];

        var paymentData = canViewPayments
            ? await paymentAllocationRepository.GetTenantPanelDataAsync(
                new GetTenantPanelPaymentDataInput(
                    tenantId.Value,
                    input.Today),
                scope)
            : new TenantPanelPaymentDataDto([], []);

        var turkishCulture = CultureInfo.GetCultureInfo("tr-TR");
        var monthlyCashFlow = new List<TenantPanelMonthlyCashFlowDto>();
        if (canViewPayments)
        {
            for (var monthOffset = 5; monthOffset >= 0; monthOffset--)
            {
                var month = new DateTime(input.Today.Year, input.Today.Month, 1)
                    .AddMonths(-monthOffset);
                var expected = chargeData.MonthlyExpected
                    .FirstOrDefault(item =>
                        item.Year == month.Year && item.Month == month.Month)?.Total ?? 0m;
                var paid = paymentData.MonthlyPaid
                    .FirstOrDefault(item =>
                        item.Year == month.Year && item.Month == month.Month)?.Total ?? 0m;

                monthlyCashFlow.Add(new TenantPanelMonthlyCashFlowDto(
                    turkishCulture.DateTimeFormat.GetAbbreviatedMonthName(month.Month),
                    expected,
                    paid));
            }
        }

        var upcomingCharges = chargeData.UpcomingCharges.Select(charge =>
        {
            var dayDifference = TenantPanelSchedulePolicy.CalculateDueDayDifference(charge.DueDate, input.Today);
            var urgency = TenantPanelSchedulePolicy.DetermineUpcomingChargeUrgency(dayDifference);
            var borderColor = urgency switch
            {
                UpcomingChargeUrgency.Overdue => "red",
                UpcomingChargeUrgency.DueSoon => "amber",
                _ => "emerald"
            };

            return new TenantPanelUpcomingChargeDto(
                charge.ChargeId,
                KiraTakip.Domain.Charges.BillingPeriodLabel.Format(charge.PeriodStart, charge.PeriodEnd, charge.PeriodMonths),
                string.IsNullOrEmpty(charge.SpaceName) ? "—" : charge.SpaceName,
                charge.DueDate,
                dayDifference,
                charge.RemainingAmount,
                borderColor);
        }).ToList();

        var recentPayments = paymentData.RecentPayments.Select(payment =>
            new TenantPanelRecentPaymentDto(
                payment.PaymentId,
                payment.PaymentDate,
                payment.Amount,
                payment.PaymentChannel switch
                {
                    PaymentChannel.BankTransfer => "Havale",
                    PaymentChannel.Eft => "EFT",
                    PaymentChannel.Cash => "Nakit",
                    _ => "Diğer"
                },
                payment.Status switch
                {
                    PaymentStatus.Approved => "Onaylandı",
                    PaymentStatus.Rejected => "Reddedildi",
                    _ => "Onay Bekliyor"
                },
                payment.Status switch
                {
                    PaymentStatus.Approved => "emerald",
                    PaymentStatus.Rejected => "red",
                    _ => "amber"
                }))
            .ToList();

        return new TenantPanelDashboardDto(
            tenant.DisplayName,
            tenant.Type,
            user.AdSoyad ?? user.Email ?? "Kullanıcı",
            activeLeaseCount,
            chargeData.TotalOutstandingDebt,
            chargeData.UpcomingPaymentCount,
            chargeData.UpcomingPaymentAmount,
            chargeData.OverdueCount,
            chargeData.OverdueAmount,
            monthlyCashFlow,
            debtTypeDistribution,
            chargeData.DebtBalanceSparkline,
            upcomingCharges,
            recentPayments);
    }
}
