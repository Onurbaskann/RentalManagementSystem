using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Settings;
using KiraTakip.Services.Interfaces.Spaces;
using Microsoft.Extensions.Options;

namespace KiraTakip.Web.HostedServices;

public sealed class PreAllocationExpirationBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<PreAllocationExpirationSettings> options,
    ILogger<PreAllocationExpirationBackgroundService> logger) : BackgroundService
{
    private readonly PreAllocationExpirationSettings _settings = Validate(options.Value);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_settings.Enabled)
        {
            logger.LogInformation("Ön tahsis süre dolumu görevi devre dışı.");
            return;
        }

        logger.LogInformation(
            "Ön tahsis süre dolumu görevi başladı. Aralık: {IntervalMinutes} dakika, batch: {BatchSize}.",
            _settings.IntervalMinutes,
            _settings.BatchSize);

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(_settings.IntervalMinutes));
        do
        {
            await ProcessBatchSafelyAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task ProcessBatchSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            List<int> candidateIds;
            using (var candidateScope = scopeFactory.CreateScope())
            {
                var service = candidateScope.ServiceProvider
                    .GetRequiredService<IPreAllocationExpirationService>();
                candidateIds = await service.FindCandidatesAsync(
                    new FindPreAllocationExpirationCandidatesInput(_settings.BatchSize));
            }

            var expiredCount = 0;
            foreach (var preAllocationId in candidateIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using var itemScope = scopeFactory.CreateScope();
                    var service = itemScope.ServiceProvider
                        .GetRequiredService<IPreAllocationExpirationService>();
                    if (await service.ExpireAsync(new ExpirePreAllocationInput(preAllocationId)))
                        expiredCount++;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    logger.LogError(
                        exception,
                        "Ön tahsis {PreAllocationId} süresi doldu olarak işaretlenemedi; sonraki periyotta yeniden denenecek.",
                        preAllocationId);
                }
            }

            if (expiredCount > 0)
            {
                logger.LogInformation(
                    "Ön tahsis süre dolumu turunda {ExpiredCount} kayıt süresi doldu olarak işaretlendi.",
                    expiredCount);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Ön tahsis süre dolumu batch'i başarısız oldu; sonraki periyotta yeniden denenecek.");
        }
    }

    private static PreAllocationExpirationSettings Validate(
        PreAllocationExpirationSettings settings)
    {
        if (settings.IntervalMinutes <= 0 || settings.BatchSize <= 0)
            throw new InvalidOperationException(
                "Ön tahsis süre dolumu aralığı ve batch boyutu pozitif olmalıdır.");
        return settings;
    }
}
