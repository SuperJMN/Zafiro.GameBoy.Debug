using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Zafiro.GameBoy.Debug.Core;
using Zafiro.GameBoy.Debug.Core.RetroArch;
using Zafiro.GameBoy.Debug.Emulator;

namespace Zafiro.GameBoy.Debug.Mcp;

/// <summary>Runs the RetroArch-compatible command endpoint for the lifetime of the server when <c>--command-port</c> is given.</summary>
public sealed class CommandEndpointService(
    int port,
    ManagedGameBoyDebugSession session,
    SynchronizedGameBoyDebugSession synchronized,
    ILogger<CommandEndpointService> logger) : IHostedService, IDisposable
{
    private RetroArchCommandEndpoint? endpoint;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        endpoint = GameBoyCommandEndpoint.Start(port, session, synchronized);
        logger.LogInformation("RetroArch-compatible command endpoint listening on udp://{EndPoint}", endpoint.LocalEndPoint);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        endpoint?.Dispose();
        endpoint = null;
    }
}
