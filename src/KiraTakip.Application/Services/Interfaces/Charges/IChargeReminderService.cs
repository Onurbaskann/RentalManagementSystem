using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.ChargeReminder;

namespace KiraTakip.Services.Interfaces.Charges;

public interface IChargeReminderService
{
    Task<int> GetDebtorCountAsync(CancellationToken cancellationToken = default);
    Task SendDebtRemindersAsync(CancellationToken cancellationToken = default);
}
