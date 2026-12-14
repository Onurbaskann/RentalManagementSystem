namespace KiraTakip.Services.Interfaces.Leases;

/// <summary>
/// Geçerli kullanıcının sözleşme onaylayıcısı olup olmadığını ekranla aynı yetki kaynağından (rol izinleri,
/// süper yönetici) söyler. Onaylayıcı başkasının Onay Bekliyor taslağını düzenleyebilir; kural servistedir.
/// </summary>
public interface ILeaseApproverPolicy
{
    Task<bool> CanApproveLeaseAsync(CancellationToken cancellationToken = default);

    Task<bool> CanApproveGroupAsync(CancellationToken cancellationToken = default);
}
