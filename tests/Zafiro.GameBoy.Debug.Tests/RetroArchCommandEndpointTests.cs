using System.Net;
using System.Net.Sockets;
using System.Text;
using Zafiro.GameBoy.Debug.Core;
using Zafiro.GameBoy.Debug.Core.RetroArch;
using Zafiro.GameBoy.Debug.Emulator;

namespace Zafiro.GameBoy.Debug.Tests;

public sealed class RetroArchCommandEndpointTests : IDisposable
{
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(5);

    private readonly string romPath;
    private readonly ManagedGameBoyDebugSession managed = new();
    private readonly SynchronizedGameBoyDebugSession session;
    private readonly RetroArchCommandEndpoint endpoint;
    private readonly UdpClient client = new(new IPEndPoint(IPAddress.Loopback, 0));

    public RetroArchCommandEndpointTests()
    {
        romPath = Path.Combine(Path.GetTempPath(), "zafiro-gameboy-debug-tests", $"endpoint-{Guid.NewGuid():N}.gb");
        Directory.CreateDirectory(Path.GetDirectoryName(romPath)!);
        File.WriteAllBytes(romPath, CreateCopyRom());
        session = new SynchronizedGameBoyDebugSession(managed);
        endpoint = GameBoyCommandEndpoint.Start(0, managed, session);
    }

    [Fact]
    public void Endpoint_binds_to_loopback_only()
    {
        Assert.Equal(IPAddress.Loopback, endpoint.LocalEndPoint.Address);
        Assert.NotEqual(0, endpoint.LocalEndPoint.Port);
    }

    [Fact]
    public void Status_is_contentless_before_a_rom_is_loaded()
    {
        Assert.Equal("GET_STATUS CONTENTLESS", Ask("GET_STATUS"));
    }

    [Fact]
    public void Version_and_status_answer_with_a_rom_loaded()
    {
        Load();
        var crc = Crc32.Compute(File.ReadAllBytes(romPath));

        Assert.Equal("1.22.0", Ask("VERSION"));
        Assert.Equal($"GET_STATUS PLAYING gameboy,HOSTTEST,crc32={crc:x8}", Ask("GET_STATUS"));
    }

    [Fact]
    public void An_empty_datagram_does_not_block_later_commands()
    {
        client.Send([], 0, endpoint.LocalEndPoint);

        Assert.Equal("1.22.0", Ask("VERSION"));
    }

    [Fact]
    public void Reads_use_cpu_bus_addresses()
    {
        Load();
        session.WriteMemory(0xC000, [0xA1, 0x01, 0xB9]);

        Assert.Equal("READ_CORE_RAM c000 A1 01 B9", Ask("READ_CORE_RAM C000 3"));
    }

    [Fact]
    public void Out_of_range_reads_answer_minus_one()
    {
        Load();

        Assert.Equal("READ_CORE_RAM fffe -1", Ask("READ_CORE_RAM FFFE 3"));
    }

    [Fact]
    public void Reads_answer_minus_one_without_a_rom()
    {
        Assert.Equal("READ_CORE_RAM c000 -1", Ask("READ_CORE_RAM C000 1"));
    }

    [Fact]
    public void Written_value_is_read_by_the_cpu_on_the_next_frame()
    {
        Load();

        Send("WRITE_CORE_RAM C100 5A");
        Assert.Equal("READ_CORE_RAM c100 5A 00", Ask("READ_CORE_RAM C100 2"));

        session.RunFrame(1);

        Assert.Equal("READ_CORE_RAM c100 5A 5A", Ask("READ_CORE_RAM C100 2"));
    }

    [Fact]
    public void Writes_outside_ram_are_dropped()
    {
        Load();
        var lcdc = session.ReadMemory(0xFF40, 1).Value.BytesHex;

        Send("WRITE_CORE_RAM FF40 00");
        Send("WRITE_CORE_RAM C1FF 01 02");
        Ask("VERSION");

        Assert.Equal(lcdc, session.ReadMemory(0xFF40, 1).Value.BytesHex);
        Assert.Equal("READ_CORE_RAM c1ff 01 02", Ask("READ_CORE_RAM C1FF 2"));
    }

    [Fact]
    public void Host_writes_are_not_recorded_as_cpu_writes()
    {
        Load();

        Send("WRITE_CORE_RAM C180 77");
        Ask("VERSION");

        var writer = session.FindLastWriter(0xC180);
        Assert.False(writer.Value.Found);
    }

    [Fact]
    public void Commands_are_served_at_frame_boundaries_during_a_long_run()
    {
        Load();
        // The ROM never touches 0xC180/0xC181: host accesses to them must not stop the run.
        session.SetWatchpoint(0xC180, WatchpointMode.Write);
        session.SetWatchpoint(0xC181, WatchpointMode.Read);
        var runStarted = new ManualResetEventSlim();
        var runFinished = false;
        DebugResult<RunFrameResult> run = default;
        var runner = new Thread(() =>
        {
            runStarted.Set();
            run = session.RunFrame(600);
            Volatile.Write(ref runFinished, true);
        });

        runner.Start();
        runStarted.Wait();
        var servedDuringRun = new List<bool>();
        for (byte value = 1; value <= 3; value++)
        {
            Send($"WRITE_CORE_RAM C180 {value:X2}");
            Send($"WRITE_CORE_RAM C100 {value:X2}");
            Assert.True(WaitForCpuCopy(value), $"The CPU never copied host value {value:X2}.");
            servedDuringRun.Add(!Volatile.Read(ref runFinished));
            Ask("READ_CORE_RAM C181 1");
        }

        runner.Join();

        Assert.Equal([true, true, true], servedDuringRun);
        Assert.True(run.IsSuccess, run.Error?.Message);
        Assert.Equal(600, run.Value.FramesRun);
    }

    public void Dispose()
    {
        endpoint.Dispose();
        client.Dispose();
        session.Dispose();
        File.Delete(romPath);
    }

    private bool WaitForCpuCopy(byte value)
    {
        var expected = $"READ_CORE_RAM c100 {value:X2} {value:X2}";
        var deadline = DateTime.UtcNow + ReplyTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (Ask("READ_CORE_RAM C100 2") == expected)
            {
                return true;
            }
        }

        return false;
    }

    private void Load()
    {
        var loaded = session.LoadRom(romPath);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
    }

    private void Send(string command)
    {
        var payload = Encoding.ASCII.GetBytes(command + "\n");
        client.Send(payload, payload.Length, endpoint.LocalEndPoint);
    }

    private string Ask(string command)
    {
        Send(command);
        var receive = client.ReceiveAsync();
        Assert.True(receive.Wait(ReplyTimeout), $"No reply to '{command}'.");
        return Encoding.ASCII.GetString(receive.Result.Buffer).TrimEnd('\n');
    }

    // Copies [0xC100] to [0xC101] forever.
    private static byte[] CreateCopyRom()
    {
        var rom = new byte[0x8000];
        byte[] program =
        [
            0xFA, 0x00, 0xC1, // LD A, [0xC100]
            0xEA, 0x01, 0xC1, // LD [0xC101], A
            0x18, 0xF8,       // JR -8
        ];
        program.CopyTo(rom, 0x100);
        "HOSTTEST"u8.ToArray().CopyTo(rom, 0x134);
        return rom;
    }
}
