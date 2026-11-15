using System.ServiceProcess;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FanControl.Service;

/// <summary>Windows service lifetime that forwards suspend/resume to the host.</summary>
internal sealed class PowerAwareServiceLifetime : WindowsServiceLifetime
{
    private readonly FanControlHost _host;
    private readonly ILogger _logger;

    public PowerAwareServiceLifetime(
        IHostEnvironment environment,
        IHostApplicationLifetime applicationLifetime,
        ILoggerFactory loggerFactory,
        IOptions<HostOptions> optionsAccessor,
        IOptions<WindowsServiceLifetimeOptions> windowsServiceOptionsAccessor,
        FanControlHost host)
        : base(environment, applicationLifetime, loggerFactory, optionsAccessor, windowsServiceOptionsAccessor)
    {
        _host = host;
        _logger = loggerFactory.CreateLogger<PowerAwareServiceLifetime>();
        CanHandlePowerEvent = true;
        CanShutdown = true;
    }

    protected override bool OnPowerEvent(PowerBroadcastStatus powerStatus)
    {
        _logger.LogInformation("Power event: {Event}", powerStatus);
        switch (powerStatus)
        {
            case PowerBroadcastStatus.Suspend:
                _host.Suspend();
                break;
            case PowerBroadcastStatus.ResumeAutomatic:
            case PowerBroadcastStatus.ResumeSuspend:
            case PowerBroadcastStatus.ResumeCritical:
                _host.Resume();
                break;
        }
        return true;
    }
}
