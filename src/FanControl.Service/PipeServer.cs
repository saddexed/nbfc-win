using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using FanControl.Ipc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FanControl.Service;

/// <summary>
/// Named-pipe endpoint for the CLI and tray app. Newline-delimited JSON, one request/response per line.
/// SYSTEM and Administrators have full control; interactive (logged-on) users may read/write so the
/// tray app works without elevation — the same trust model as NBFC's WCF endpoint.
/// </summary>
internal sealed class PipeServer(FanControlHost host, string pipeName, ILogger<PipeServer> logger) : BackgroundService
{
    private const int MaxLineLength = 64 * 1024;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = CreatePipe(pipeName);
                await pipe.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                if (pipe is not null)
                    await pipe.DisposeAsync().ConfigureAwait(false);
                break;
            }
            catch (Exception ex)
            {
                // Never let a pipe error take the whole service (and fan control) down.
                if (pipe is not null)
                    await pipe.DisposeAsync().ConfigureAwait(false);
                logger.LogError(ex, "Pipe {Pipe} failed; retrying.", pipeName);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                continue;
            }

            _ = HandleClientAsync(pipe, stoppingToken);
        }
    }

    internal static NamedPipeServerStream CreatePipe(string name)
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        // Allow the creating account to add further server instances (needed when not running as SYSTEM/admin, e.g. tests).
        if (WindowsIdentity.GetCurrent().User is { } self)
            security.AddAccessRule(new PipeAccessRule(self, PipeAccessRights.FullControl, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            name,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 0,
            outBufferSize: 0,
            security);
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using (pipe.ConfigureAwait(false))
        {
            try
            {
                var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                using var reader = new StreamReader(pipe, utf8, leaveOpen: true);
                var writer = new StreamWriter(pipe, utf8, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
                await using (writer.ConfigureAwait(false))
                {
                    while (!ct.IsCancellationRequested)
                    {
                        string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                        if (line is null)
                            break;

                        IpcResponse response;
                        if (line.Length > MaxLineLength)
                        {
                            response = IpcResponse.Failure("Request too large.");
                        }
                        else
                        {
                            try
                            {
                                var request = Protocol.Deserialize<IpcRequest>(line);
                                // Host calls block on EC I/O; keep them off the pipe's async continuation.
                                response = await Task.Run(() => IpcDispatcher.Handle(host, request), ct).ConfigureAwait(false);
                            }
                            catch (JsonException ex)
                            {
                                response = IpcResponse.Failure($"Malformed request: {ex.Message}");
                            }
                        }
                        await writer.WriteLineAsync(Protocol.Serialize(response).AsMemory(), ct).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // Client went away or service is stopping.
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected error handling a pipe client.");
            }
        }
    }
}
