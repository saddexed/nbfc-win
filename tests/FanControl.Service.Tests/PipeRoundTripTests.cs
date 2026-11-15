using FanControl.Ipc;
using Microsoft.Extensions.Logging.Abstractions;

namespace FanControl.Service.Tests;

public class PipeRoundTripTests
{
    [Fact]
    public async Task ClientAndServer_ExchangeRequestsOverRealPipe()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();
        string pipeName = "FanControl.Test." + Guid.NewGuid().ToString("N");
        var server = new PipeServer(host, pipeName, NullLogger<PipeServer>.Instance);
        await server.StartAsync(CancellationToken.None);
        try
        {
            var client = new FanControlClient(pipeName);

            var set = await client.SendAsync(new IpcRequest(Commands.SetConfig, ConfigId: TestEnvironment.HpConfigId));
            Assert.True(set.Ok, set.Error);

            var speed = await client.SendAsync(new IpcRequest(Commands.SetSpeed, Fan: 1, Speed: 42));
            Assert.True(speed.Ok, speed.Error);
            Assert.Equal(42, env.Hardware.Ec.Registers[44]);

            // Several concurrent clients.
            var statuses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.GetStatusAsync()));
            Assert.All(statuses, s => Assert.Equal("GPU", s.Status!.Fans[1].Name));

            var error = await client.SendAsync(new IpcRequest(Commands.SetSpeed, Fan: 9, Speed: 10));
            Assert.False(error.Ok);
        }
        finally
        {
            await server.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Client_ReportsServiceUnavailable()
    {
        var client = new FanControlClient("FanControl.Test.Missing." + Guid.NewGuid().ToString("N"))
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(200),
        };

        await Assert.ThrowsAsync<ServiceUnavailableException>(() => client.GetStatusAsync());
    }
}
