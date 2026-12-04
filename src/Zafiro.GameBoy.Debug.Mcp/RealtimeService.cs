using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Zafiro.GameBoy.Debug.Core;

namespace Zafiro.GameBoy.Debug.Mcp;

/// <summary>Starts the real-time background run with the server when <c>--realtime</c> is given.</summary>
public sealed class RealtimeService(RealtimeRunner runner, ILogger<RealtimeService> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        runner.Start();
        logger.LogInformation("Real-time mode on: the emulator runs at {Fps:F2} frames per second between tool calls", RealtimeRunner.FramesPerSecond);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        runner.Stop();
        return Task.CompletedTask;
    }
}
