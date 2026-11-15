using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FanControl.Service;

/// <summary>Calls <see cref="FanControlHost.Tick"/> every poll interval; logs errors once per distinct message.</summary>
internal sealed class ControlLoopService(FanControlHost host, ILogger<ControlLoopService> logger) : BackgroundService
{
    private const int PersistentFailureThreshold = 3;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield(); // don't block host startup on hardware initialization

        try
        {
            host.Initialize();
            string? lastLoggedError = null;
            int consecutiveFailures = 0;

            while (!stoppingToken.IsCancellationRequested)
            {
                if (host.Tick())
                {
                    if (lastLoggedError is not null)
                        logger.LogInformation("Fan control recovered after {Count} failed updates.", consecutiveFailures);
                    lastLoggedError = null;
                    consecutiveFailures = 0;
                }
                else
                {
                    // A single missed poll (EC contention with Windows' ACPI driver) is harmless;
                    // only report failures that persist.
                    consecutiveFailures++;
                    string? error = host.GetStatus().LastError;
                    if (consecutiveFailures >= PersistentFailureThreshold && error != lastLoggedError)
                    {
                        logger.LogError("Fan control update failed {Count} times in a row: {Error}", consecutiveFailures, error);
                        lastLoggedError = error;
                    }
                    else
                    {
                        logger.LogDebug("Fan control update failed: {Error}", error);
                    }
                }

                try
                {
                    await Task.Delay(host.PollInterval, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogCritical(ex, "Control loop crashed; stopping the service so it can be restarted.");
            BackgroundFault.Record();
            throw;
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        host.Dispose(); // hand the fans back to the firmware before the process exits
    }
}

/// <summary>Records that a background service faulted so the process exits non-zero (triggers SCM recovery).</summary>
internal static class BackgroundFault
{
    private static volatile bool s_occurred;

    public static bool Occurred => s_occurred;

    public static void Record()
    {
        s_occurred = true;
        Environment.ExitCode = 1;
    }
}
