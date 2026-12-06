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
        session = new SynchronizedGameBoyDebugSession(managed);
        endpoint = GameBoyCommandEndpoint.Start(0, managed, session);
        realtime = new RealtimeRunner(session);
    }

    [Fact]
    public void Command_port_answers_while_frames_advance_at_about_60_fps_between_debug_calls()
    {
        Load(TestRoms.CopyLoop());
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
        Load(TestRoms.CopyLoop());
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
        Load(TestRoms.CopyLoop());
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
        Load(TestRoms.CopyLoop());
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

        Load(TestRoms.CopyLoop());

        Assert.True(idle.Running);
        Assert.Equal(0UL, idle.FramesRun);
        Assert.True(WaitUntil(() => Frames() > 0), "No frame ran after loading the ROM.");
    }

    [Fact]
    public void Starting_again_after_a_breakpoint_continues_past_it_until_its_next_pass()
    {
        Load(TestRoms.EveryFourFrames());
        session.SetBreakpoint(TestRoms.EveryFourFramesPush, null);
        realtime.Start();
        Assert.True(WaitUntil(() => !realtime.State.Running), "The run never reached the breakpoint.");
        var framesAtFirstHit = Frames();

        realtime.Start();
        Assert.True(WaitUntil(() => !realtime.State.Running), "The run never stopped again.");

        Assert.Equal("breakpoint", realtime.State.StopReason);
        Assert.Equal("0x0114", session.ReadRegisters().Value.Pc);
        Assert.InRange(realtime.State.FramesRun, 3UL, 5UL);
        Assert.InRange(Frames() - framesAtFirstHit, 3UL, 5UL);
    }

    [Fact]
    public void Starting_again_after_a_watchpoint_continues_past_the_access_that_stopped_it()
    {
        Load(TestRoms.EveryFourFrames());
        session.SetWatchpointRange(TestRoms.EveryFourFramesStack, 2, WatchpointMode.Write);
        realtime.Start();
        Assert.True(WaitUntil(() => !realtime.State.Running), "The run never reached the watchpoint.");
        var framesAtFirstHit = Frames();

        // PUSH BC writes both watched bytes: the run must not stop again on the second one.
        realtime.Start();
        Assert.True(WaitUntil(() => !realtime.State.Running), "The run never stopped again.");

        Assert.Equal("watchpoint", realtime.State.StopReason);
        Assert.InRange(realtime.State.FramesRun, 3UL, 5UL);
        Assert.InRange(Frames() - framesAtFirstHit, 3UL, 5UL);
    }

    [Fact]
    public void The_run_continues_past_a_breakpoint_a_tool_call_stopped_on()
    {
        Load(TestRoms.EveryFourFrames());
        realtime.Start();
        ContinueResult? stop = null;

        // One atomic call, like a tool: the background run cannot reach the breakpoint first.
        session.RunExclusive(() =>
        {
            session.SetBreakpoint(TestRoms.EveryFourFramesPush, null);
            stop = session.ContinueUntilBreak(1_000_000).Value;
        });
        var framesAtToolStop = Frames();
        Assert.True(WaitUntil(() => !realtime.State.Running), "The run never stopped.");

        Assert.Equal("breakpoint", stop?.Reason);
        Assert.Equal("breakpoint", realtime.State.StopReason);
        Assert.InRange(Frames() - framesAtToolStop, 3UL, 5UL);
    }

    [Fact]
    public void Frames_per_second_after_loading_a_rom_match_the_target_even_when_the_run_waited_for_it()
    {
        realtime.Start();
        Thread.Sleep(500);

        Load(TestRoms.CopyLoop());
        Assert.True(WaitUntil(() => realtime.State.FramesRun >= 30), "The run never reached 30 frames.");
        var state = realtime.State;

        Assert.InRange(state.FramesRun / state.ElapsedSeconds, 50, 66);
    }

    [Fact]
    public void Oam_reads_in_real_time_return_the_table_the_game_copies_each_frame_even_while_its_dma_runs()
    {
        Load(TestRoms.FrameEndDma());
        byte[] table = [.. Enumerable.Range(0, 0xA0).Select(value => (byte)(value ^ 0x5A))];
        session.WriteMemory(0xC000, table);
        session.RunFrame(2);
        var expected = $"READ_CORE_MEMORY fe00 {string.Join(' ', table.Select(b => b.ToString("X2")))}";
        realtime.Start();

        var replies = Enumerable.Range(0, 100).Select(_ => Ask("READ_CORE_MEMORY FE00 160")).ToList();

        Assert.All(replies, reply => Assert.Equal(expected, reply));
        Assert.Equal(table[..4], OamSpriteBytes(session.ReadOam().Value.Sprites[0]));
    }

    [Fact]
    public void A_burst_of_reads_sent_together_is_answered_before_the_next_frame_runs()
    {
        Load(TestRoms.FrameEndDma());
        realtime.Start();
        Assert.True(WaitUntil(() => Frames() > 2), "The real-time run never ran a frame.");

        for (var burst = 0; burst < 10; burst++)
        {
            foreach (var _ in Enumerable.Range(0, 23))
            {
                Send($"READ_CORE_MEMORY {TestRoms.FrameEndDmaCounter:X4} 1");

                // A host builds each command before sending it, so the datagrams of a burst arrive a little apart.
                BusyWait(TimeSpan.FromMicroseconds(200));
            }

            var replies = Enumerable.Range(0, 23).Select(_ => Receive()).ToList();

            Assert.Single(replies.Distinct());
        }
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

    private static void BusyWait(TimeSpan duration)
    {
        var start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start) < duration)
        {
        }
    }

    private void Load(byte[] rom)
    {
        File.WriteAllBytes(romPath, rom);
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
        return Receive();
    }

    private string Receive()
    {
        var receive = client.ReceiveAsync();
        Assert.True(receive.Wait(Timeout), "No reply.");
        return Encoding.ASCII.GetString(receive.Result.Buffer).TrimEnd('\n');
    }

    private static byte[] OamSpriteBytes(OamSprite sprite) =>
        [(byte)sprite.Y, (byte)sprite.X, Convert.ToByte(sprite.Tile[2..], 16), Convert.ToByte(sprite.Attributes[2..], 16)];
}
