namespace DesignReviewMcp;

/// <summary>
/// Keeps extensions current while the server runs. Check times are persisted by <see cref="Extensions"/>,
/// so restarting the server neither skips nor repeats a check.
/// </summary>
public sealed class ExtensionUpdateWorker(
    Settings settings,
    Extensions extensions,
    ILogger<ExtensionUpdateWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Updates.Enabled || !settings.Extensions.Any(extension => extension.AutoUpdate))
        {
            logger.LogInformation("Automatic extension updates are disabled");
            return;
        }

        while (true)
        {
            foreach (var state in await extensions.Refresh(name: null, manual: false, stoppingToken))
            {
                logger.LogInformation(
                    "Extension {Package} {Version}: {Outcome}",
                    state.Package,
                    state.Version ?? "(none)",
                    state.Outcome);
            }

            var delay = extensions.NextCheckDelay(DateTimeOffset.UtcNow);
            logger.LogInformation("Next extension update check at {NextCheck:g}", DateTimeOffset.Now + delay);
            await Task.Delay(delay, stoppingToken);
        }
    }
}
