using FanControl.Ipc;
using FanControl.Service;
using Microsoft.Extensions.Hosting.WindowsServices;

// Runs as a Windows service (LocalSystem) when installed, or as a console app from an
// elevated terminal for testing.
var paths = ServicePaths.Default;
SecureDataDirectory.Ensure(Path.GetDirectoryName(paths.SettingsFile)!);

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options => options.ServiceName = "nbfc-win");
if (WindowsServiceHelpers.IsWindowsService())
    builder.Services.AddSingleton<IHostLifetime, PowerAwareServiceLifetime>();

builder.Services.AddSingleton(paths);
builder.Services.AddSingleton<HardwareFactory>();
builder.Services.AddSingleton<IHardwareFactory>(sp => sp.GetRequiredService<HardwareFactory>());
builder.Services.AddSingleton<FanControlHost>();
builder.Services.AddHostedService<ControlLoopService>();
builder.Services.AddHostedService(sp => new PipeServer(
    sp.GetRequiredService<FanControlHost>(),
    Protocol.PipeName,
    sp.GetRequiredService<ILogger<PipeServer>>()));

try
{
    builder.Build().Run();
}
catch (Exception)
{
    Environment.ExitCode = 1;
    throw;
}

// A faulted background service stops the host; report a failure exit code so the
// service recovery actions (restart) apply instead of Windows treating it as a clean stop.
if (BackgroundFault.Occurred)
    Environment.ExitCode = 1;
