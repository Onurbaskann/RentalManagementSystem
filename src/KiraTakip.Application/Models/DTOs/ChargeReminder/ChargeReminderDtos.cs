namespace KiraTakip.Models.Dtos.ChargeReminder;

public record GetPendingChargeRemindersInput(
    DateTime DueDateLimit,
    SpaceAccessScope Scope);
