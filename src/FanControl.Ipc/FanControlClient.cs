using System.IO.Pipes;
using System.Text;

namespace FanControl.Ipc;

/// <summary>Talks to the nbfc-win service. One pipe connection per request.</summary>
public sealed class FanControlClient(string pipeName = Protocol.PipeName)
{
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan ResponseTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public async Task<IpcResponse> SendAsync(IpcRequest request, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(ConnectTimeout + ResponseTimeout);

        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(ConnectTimeout, cts.Token);
        }
        catch (TimeoutException)
        {
            throw new ServiceUnavailableException("The nbfc-win service is not running.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new ServiceUnavailableException("Access to the nbfc-win service was denied.");
        }

        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        using var reader = new StreamReader(pipe, utf8, leaveOpen: true);
        await using var writer = new StreamWriter(pipe, utf8, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };

        await writer.WriteLineAsync(Protocol.Serialize(request).AsMemory(), cts.Token);
        string? line = await reader.ReadLineAsync(cts.Token);
        if (line is null)
            throw new ServiceUnavailableException("The nbfc-win service closed the connection.");
        return Protocol.Deserialize<IpcResponse>(line);
    }

    /// <param name="includeGpu">Also read the discrete GPU (only while it is shown: reading may keep it awake).</param>
    public Task<IpcResponse> GetStatusAsync(bool includeGpu = false, CancellationToken ct = default) =>
        SendAsync(new IpcRequest(Commands.Status, Gpu: includeGpu ? true : null), ct);
}

public sealed class ServiceUnavailableException(string message) : Exception(message);
