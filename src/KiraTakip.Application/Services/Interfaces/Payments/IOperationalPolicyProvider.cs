using KiraTakip.Models.Settings;

namespace KiraTakip.Services.Interfaces.Payments;

public interface IOperationalPolicyProvider
{
    OperationalPolicySettings Current { get; }
    bool TryGetCurrent(out OperationalPolicySettings settings);
    Task RefreshAsync(CancellationToken cancellationToken = default);
}
