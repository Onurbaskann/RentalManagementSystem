namespace KiraTakip.Services.Interfaces.Leases;

/// <summary>
/// Geçerli kullanıcının sözleşme başvurusundaki yetkilerini ekranla aynı yetki kaynağından (rol izinleri,
/// süper yönetici) söyler: onaylayıcılık ve faturalanan alanı düzenleme. Kural servistedir.
/// </summary>
public interface ILeaseApproverPolicy
{
    Task<bool> CanApproveLeaseAsync(CancellationToken cancellationToken = default);

    Task<bool> CanApproveGroupAsync(CancellationToken cancellationToken = default);

    Task<bool> CanEditBilledAreaAsync(CancellationToken cancellationToken = default);
}
