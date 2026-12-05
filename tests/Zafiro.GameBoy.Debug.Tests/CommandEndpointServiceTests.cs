using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Zafiro.GameBoy.Debug.Core;
using Zafiro.GameBoy.Debug.Emulator;
using Zafiro.GameBoy.Debug.Mcp;

namespace Zafiro.GameBoy.Debug.Tests;

public sealed class CommandEndpointServiceTests : IDisposable
{
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(5);

    private readonly string romPath;
    private readonly UdpClient client = new(new IPEndPoint(IPAddress.Loopback, 0));

    public CommandEndpointServiceTests()
    {
        romPath = Path.Combine(Path.GetTempPath(), "zafiro-gameboy-debug-tests", $"endpoint-service-{Guid.NewGuid():N}.gb");
        Directory.CreateDirectory(Path.GetDirectoryName(romPath)!);
        File.WriteAllBytes(romPath, TestRoms.CopyLoop());
    }

    [Fact]
    public async Task Two_servers_on_port_zero_report_different_ports_that_reach_their_own_emulator()
    {
        using var first = new Server(0);
        using var second = new Server(0);
        first.LoadWithByteAtC000(romPath, 0x11);
        second.LoadWithByteAtC000(romPath, 0x22);

        await first.Service.StartAsync(CancellationToken.None);
        await second.Service.StartAsync(CancellationToken.None);
        var firstState = Assert.IsType<CommandEndpointState>(GameBoyDebugTools.GetCommandEndpoint(first.Service));
        var secondState = Assert.IsType<CommandEndpointState>(GameBoyDebugTools.GetCommandEndpoint(second.Service));

        Assert.True(firstState.Enabled);
        Assert.True(secondState.Enabled);
        Assert.Equal("127.0.0.1", firstState.Host);
        Assert.NotEqual(firstState.Port, secondState.Port);
        Assert.Equal("READ_CORE_RAM c000 11", Ask(firstState.Port!.Value, "READ_CORE_RAM C000 1"));
        Assert.Equal("READ_CORE_RAM c000 22", Ask(secondState.Port!.Value, "READ_CORE_RAM C000 1"));
    }

    [Fact]
    public async Task Endpoint_is_reported_off_when_the_server_has_no_command_port()
    {
        using var server = new Server(null);

        await server.Service.StartAsync(CancellationToken.None);

        Assert.Equal(CommandEndpointState.Off, GameBoyDebugTools.GetCommandEndpoint(server.Service));
    }

    [Fact]
    public async Task Endpoint_is_reported_off_once_the_server_stops()
    {
        using var server = new Server(0);
        await server.Service.StartAsync(CancellationToken.None);

        await server.Service.StopAsync(CancellationToken.None);

        Assert.Equal(CommandEndpointState.Off, GameBoyDebugTools.GetCommandEndpoint(server.Service));
    }

    public void Dispose()
    {
        client.Dispose();
        File.Delete(romPath);
    }

    private string Ask(int port, string command)
    {
        var payload = Encoding.ASCII.GetBytes(command + "\n");
        client.Send(payload, payload.Length, new IPEndPoint(IPAddress.Loopback, port));
        var receive = client.ReceiveAsync();
        Assert.True(receive.Wait(ReplyTimeout), $"No reply to '{command}' on port {port}.");
        return Encoding.ASCII.GetString(receive.Result.Buffer).TrimEnd('\n');
    }

    /// <summary>The services one MCP server process wires together around its own emulator.</summary>
    private sealed class Server : IDisposable
    {
        private readonly ManagedGameBoyDebugSession managed = new();
        private readonly SynchronizedGameBoyDebugSession session;

        public Server(int? commandPort)
        {
            session = new SynchronizedGameBoyDebugSession(managed);
            Service = new CommandEndpointService(commandPort, managed, session, NullLogger<CommandEndpointService>.Instance);
        }

        public CommandEndpointService Service { get; }

        public void LoadWithByteAtC000(string romPath, byte value)
        {
            var loaded = session.LoadRom(romPath);
            Assert.True(loaded.IsSuccess, loaded.Error?.Message);
            var written = session.WriteMemory(0xC000, [value]);
            Assert.True(written.IsSuccess, written.Error?.Message);
        }

        public void Dispose()
        {
            Service.Dispose();
            session.Dispose();
        }
    }
}
