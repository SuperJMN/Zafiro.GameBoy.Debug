using System.Text.Json.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Zafiro.GameBoy.Debug.Core;
using Zafiro.GameBoy.Debug.Core.RetroArch;
using Zafiro.GameBoy.Debug.Emulator;

namespace Zafiro.GameBoy.Debug.Mcp;

/// <summary>Whether the RetroArch-compatible command endpoint is listening, and where.</summary>
/// <param name="Enabled">Whether the endpoint is listening.</param>
/// <param name="Host">The loopback address it listens on; <c>null</c> while it is off.</param>
/// <param name="Port">The UDP port it listens on, the one the OS chose for <c>--command-port 0</c>; <c>null</c> while it is off.</param>
public sealed record CommandEndpointState(
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("host")] string? Host,
    [property: JsonPropertyName("port")] int? Port)
{
    public static readonly CommandEndpointState Off = new(false, null, null);
}

/// <summary>
/// Runs the RetroArch-compatible command endpoint for the lifetime of the server when <c>--command-port</c> is given
/// (<paramref name="port"/> 0 lets the OS choose a free port), and reports where it listens.
/// With a <c>null</c> <paramref name="port"/> the endpoint stays off.
/// </summary>
public sealed class CommandEndpointService(
    int? port,
    ManagedGameBoyDebugSession session,
    SynchronizedGameBoyDebugSession synchronized,
    ILogger<CommandEndpointService> logger) : IHostedService, IDisposable
{
    private volatile RetroArchCommandEndpoint? endpoint;

    /// <summary>Where the endpoint listens, or <see cref="CommandEndpointState.Off"/> while it does not.</summary>
    public CommandEndpointState State => endpoint is { } listening
        ? new CommandEndpointState(true, listening.LocalEndPoint.Address.ToString(), listening.LocalEndPoint.Port)
        : CommandEndpointState.Off;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (port is not { } requested)
        {
            return Task.CompletedTask;
        }

        var started = GameBoyCommandEndpoint.Start(requested, session, synchronized);
        endpoint = started;
        logger.LogInformation("RetroArch-compatible command endpoint listening on udp://{EndPoint}", started.LocalEndPoint);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        var listening = endpoint;
        endpoint = null;
        listening?.Dispose();
    }
}
