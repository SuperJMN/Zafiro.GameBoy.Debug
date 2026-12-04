using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Zafiro.GameBoy.Debug.Core;
using Zafiro.GameBoy.Debug.Core.RetroArch;
using Zafiro.GameBoy.Debug.Emulator;

namespace Zafiro.GameBoy.Debug.Tests;

public sealed class RealtimeRunnerTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly string romPath;
    private readonly ManagedGameBoyDebugSession managed = new();
    private readonly SynchronizedGameBoyDebugSession session;
    private readonly RetroArchCommandEndpoint endpoint;
    private readonly RealtimeRunner realtime;
    private readonly UdpClient client = new(new IPEndPoint(IPAddress.Loopback, 0));

    public RealtimeRunnerTests()
    {
        romPath = Path.Combine(Path.GetTempPath(), "zafiro-gameboy-debug-tests", $"realtime-{Guid.NewGuid():N}.gb");
        Directory.CreateDirectory(Path.GetDirectoryName(romPath)!);
        File.WriteAllBytes(romPath, TestRoms.CopyLoop());
        session = new SynchronizedGameBoyDebugSession(managed);
        endpoint = GameBoyCommandEndpoint.Start(0, managed, session);
        realtime = new RealtimeRunner(session);
    }

    [Fact]
    public void Command_port_answers_while_frames_advance_at_about_60_fps_between_debug_calls()
    {
        Load();
        realtime.Start();

        // No tool runs frames here: only the real-time run can make the CPU copy the host's value.
        Send("WRITE_CORE_RAM C100 5A");
        Assert.True(WaitUntil(() => Ask("READ_CORE_RAM C101 1") == "READ_CORE_RAM c101 5A"), "The CPU never saw the host write.");

        var clock = Stopwatch.StartNew();
        var firstFrame = Frames();
        var replies = new List<string>();
        while (clock.Elapsed < TimeSpan.FromSeconds(2))
        {
            Assert.True(session.ReadMemory(0xC100, 1).IsSuccess);
            replies.Add(Ask("READ_CORE_RAM C100 1"));
            Thread.Sleep(50);
        }

        var framesPerSecond = (Frames() - firstFrame) / clock.Elapsed.TotalSeconds;

        Assert.All(replies, reply => Assert.Equal("READ_CORE_RAM c100 5A", reply));
        Assert.InRange(framesPerSecond, 50, 66);
    }

    [Fact]
    public void A_tool_call_runs_alone_and_the_run_resumes_after_it()
    {
        Load();
        realtime.Start();

        var run = session.RunFrame(120);
        var framesAfterTool = Frames();
        Thread.Sleep(500);

        Assert.Equal(120, run.Value.FramesRun);
        Assert.True(Frames() > framesAfterTool);
        Assert.True(realtime.State.Running);
    }

    [Fact]
    public void Stopping_freezes_the_emulator()
    {
        Load();
        realtime.Start();
        Assert.True(WaitUntil(() => Frames() > 0));

        var stopped = realtime.Stop();
        var framesAtStop = Frames();
        Thread.Sleep(200);

        Assert.False(stopped.Running);
        Assert.Equal("stop_requested", stopped.StopReason);
        Assert.Equal(framesAtStop, Frames());
    }

    [Fact]
    public void A_breakpoint_stops_the_run_at_the_breakpoint()
    {
        Load();
        session.SetBreakpoint(TestRoms.CopyLoopStore, null);

        realtime.Start();
        Assert.True(WaitUntil(() => !realtime.State.Running), "The run never stopped.");

        Assert.Equal("breakpoint", realtime.State.StopReason);
        Assert.Equal("0x0103", session.ReadRegisters().Value.Pc);
    }

    [Fact]
    public void The_run_idles_without_a_rom_and_starts_emulating_once_one_is_loaded()
    {
        realtime.Start();
        Thread.Sleep(100);
        var idle = realtime.State;

        Load();

        Assert.True(idle.Running);
        Assert.Equal(0UL, idle.FramesRun);
        Assert.True(WaitUntil(() => Frames() > 0), "No frame ran after loading the ROM.");
    }

    public void Dispose()
    {
        realtime.Dispose();
        endpoint.Dispose();
        client.Dispose();
        session.Dispose();
        File.Delete(romPath);
    }

    private ulong Frames() => session.GetState().Value.Timeline.Frames;

    private static bool WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            Thread.Sleep(10);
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
        Assert.True(receive.Wait(Timeout), $"No reply to '{command}'.");
        return Encoding.ASCII.GetString(receive.Result.Buffer).TrimEnd('\n');
    }
}
