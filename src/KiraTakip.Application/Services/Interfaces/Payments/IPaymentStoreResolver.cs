using KiraTakip.Models.Dtos.PaymentStoreRouting;

namespace KiraTakip.Services.Interfaces.Payments;

public interface IPaymentStoreResolver
{
    Task<ResolvedPaymentStoreAccountDto> ResolveAsync(
        ResolvePaymentStoreInput input,
        CancellationToken cancellationToken = default);
}
