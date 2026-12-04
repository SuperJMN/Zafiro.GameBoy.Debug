using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Zafiro.GameBoy.Debug.Core;

/// <summary>Where a <see cref="RealtimeRunner"/> stands.</summary>
/// <param name="Running">Whether the background run is on.</param>
/// <param name="TargetFps">Frames per second the run aims for: the Game Boy's own rate.</param>
/// <param name="FramesRun">Frames the background run has emulated since it last started emulating: since it last
/// started, or since a ROM was loaded if it was waiting for one.</param>
/// <param name="ElapsedSeconds">Wall-clock seconds since it last started emulating, up to now or to when it stopped;
/// 0 while it waits for a ROM.</param>
/// <param name="StopReason">Why it stopped: <c>stop_requested</c>, <c>breakpoint</c>, <c>watchpoint</c> or <c>error</c>; <c>null</c> while running or before it ever ran.</param>
/// <param name="Message">Detail of an <c>error</c> stop.</param>
public sealed record RealtimeState(
    [property: JsonPropertyName("running")] bool Running,
    [property: JsonPropertyName("targetFps")] double TargetFps,
    [property: JsonPropertyName("framesRun")] ulong FramesRun,
    [property: JsonPropertyName("elapsedSeconds")] double ElapsedSeconds,
    [property: JsonPropertyName("stopReason")] string? StopReason,
    [property: JsonPropertyName("message")] string? Message);

/// <summary>
/// Runs the emulator in the background at the Game Boy's real speed (about 59.73 frames per second), one frame at a
/// time through <see cref="IGameBoyDebugSession.RunFrame"/>, so that a program attached to the game (an AI host on the
/// command endpoint) sees time pass between debug tool calls as it would on hardware.
/// </summary>
/// <remarks>
/// <para>The session must be thread-safe, such as a <see cref="SynchronizedGameBoyDebugSession"/>, and every tool must
/// reach the emulator through it. Each background frame then holds the emulator exactly like a tool call does: a tool
/// call waits at most for the frame in progress, runs alone, and the background run resumes after it. Wall-clock time
/// spent inside tool calls is not made up afterwards, so a long tool call never causes a burst of catch-up frames.</para>
/// <para>While no ROM is loaded the run idles, and its timing starts counting once one is. It stops by itself when a
/// frame ends early on a breakpoint or a watchpoint, leaving the CPU where it stopped for inspection, or when a frame
/// fails.</para>
/// <para>Starting the run, and resuming it after a tool call that moved the machine, works like a debugger's continue:
/// the instruction at the current PC runs first with breakpoints and watchpoints ignored, so the run never stops again
/// at once on the breakpoint or watchpoint it, or the tool call, stopped on.</para>
/// </remarks>
public sealed class RealtimeRunner : IDisposable
{
    /// <summary>The Game Boy's frame rate: a 4.194304 MHz clock over 70224 cycles per frame.</summary>
    public const double FramesPerSecond = 4_194_304d / 70_224d;

    private static readonly long FramePeriod = (long)(Stopwatch.Frequency / FramesPerSecond);

    private readonly SynchronizedGameBoyDebugSession session;
    private readonly object gate = new();
    private readonly object clock = new();
    private Thread? thread;
    private CancellationTokenSource? cancellation;
    private long framesRun;
    private long startedAt;
    private long stoppedAt;
    private string? stopReason;
    private string? message;
    private bool disposed;

    /// <param name="session">The session every tool reaches the emulator through; see the remarks on <see cref="RealtimeRunner"/>.</param>
    public RealtimeRunner(SynchronizedGameBoyDebugSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        this.session = session;
    }

    /// <summary>Starts the background run, or leaves it running. Never call it while holding the emulator.</summary>
    public RealtimeState Start()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            JoinStoppedRun();
            if (thread is null)
            {
                RestartClock(0);
                stopReason = null;
                message = null;
                cancellation = new CancellationTokenSource();
                var token = cancellation.Token;
                thread = new Thread(() => Run(token)) { IsBackground = true, Name = "Realtime emulation" };
                thread.Start();
            }

            return Snapshot();
        }
    }

    /// <summary>
    /// Stops the background run after the frame in progress, and returns once it has stopped. Never call it while
    /// holding the emulator: the run may be waiting for it.
    /// </summary>
    public RealtimeState Stop()
    {
        lock (gate)
        {
            if (thread is not null)
            {
                cancellation!.Cancel();
                thread.Join();
                Finish("stop_requested", null);
            }

            return Snapshot();
        }
    }

    /// <summary>Where the run stands now.</summary>
    public RealtimeState State
    {
        get
        {
            lock (gate)
            {
                JoinStoppedRun();
                return Snapshot();
            }
        }
    }

    public void Dispose()
    {
        Stop();
        lock (gate)
        {
            disposed = true;
        }
    }

    private void Run(CancellationToken token)
    {
        var next = Stopwatch.GetTimestamp();
        var emulating = false;
        TimelineCounters? lastFrameEnd = null;
        while (!token.IsCancellationRequested)
        {
            var frameStart = Stopwatch.GetTimestamp();
            DebugResult<RunFrameResult> frame;
            try
            {
                frame = RunNextFrame(lastFrameEnd);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // An unhandled exception here would take the whole server down.
                StopFromRun("error", exception.Message);
                return;
            }

            lastFrameEnd = frame.IsSuccess ? frame.Value.Timeline : null;
            if (frame.IsSuccess)
            {
                if (!emulating)
                {
                    // Time spent waiting for a ROM is not emulation time: count from the first frame it runs.
                    emulating = true;
                    RestartClock(frameStart);
                }

                AddFrames(frame.Value.FramesRun);
                if (frame.Value.HitBreakpoint || frame.Value.FramesRun < 1)
                {
                    StopFromRun(frame.Value.HitBreakpoint ? "breakpoint" : "watchpoint", null);
                    return;
                }
            }
            else if (frame.Error!.Code == "no_rom_loaded")
            {
                emulating = false;
            }
            else
            {
                StopFromRun("error", $"{frame.Error.Code}: {frame.Error.Message}");
                return;
            }

            next += FramePeriod;
            var now = Stopwatch.GetTimestamp();
            if (now - next > FramePeriod)
            {
                // A tool call held the emulator, or the host is too slow: drop the missed frames instead of catching up.
                next = now;
            }

            var wait = Stopwatch.GetElapsedTime(now, next);
            if (wait > TimeSpan.Zero && token.WaitHandle.WaitOne(wait))
            {
                return;
            }
        }
    }

    /// <summary>
    /// Runs one frame, first continuing like a debugger when the run has just started or a tool call has moved the
    /// machine since the run's last frame.
    /// </summary>
    /// <param name="lastFrameEnd">The timeline where the run's last frame ended, or <c>null</c> when it has none.</param>
    private DebugResult<RunFrameResult> RunNextFrame(TimelineCounters? lastFrameEnd)
    {
        var frame = default(DebugResult<RunFrameResult>);

        // Hold the emulator from the check to the end of the frame, so no tool call can slip in between.
        session.RunExclusive(() =>
        {
            var state = session.GetState();
            if (!state.IsSuccess)
            {
                frame = DebugResult<RunFrameResult>.Failure(state.Error!.Code, state.Error.Message);
                return;
            }

            // A halted CPU sits on no breakpoint and finishes no access, so there is nothing to continue past.
            var moved = state.Value.RomLoaded && !state.Value.Halted && state.Value.Timeline != lastFrameEnd;
            if (moved)
            {
                // Stepping runs the instruction at the PC, or finishes the one a watchpoint stopped inside,
                // without checking breakpoints or watchpoints.
                var step = session.StepInstruction(1);
                if (!step.IsSuccess)
                {
                    frame = DebugResult<RunFrameResult>.Failure(step.Error!.Code, step.Error.Message);
                    return;
                }
            }

            frame = session.RunFrame(1);
        });

        return frame;
    }

    private void StopFromRun(string reason, string? detail)
    {
        // Stop() may be holding the gate while it joins this thread; record the stop without waiting for it.
        stoppedAt = Stopwatch.GetTimestamp();
        message = detail;
        Volatile.Write(ref stopReason, reason);
    }

    private void JoinStoppedRun()
    {
        // A run that stopped by itself has nothing left to do but return.
        if (thread is not null && Volatile.Read(ref stopReason) is not null)
        {
            thread.Join();
            Finish(stopReason!, message);
        }
    }

    private void Finish(string reason, string? detail)
    {
        thread = null;
        cancellation?.Dispose();
        cancellation = null;
        if (stopReason is null)
        {
            stoppedAt = Stopwatch.GetTimestamp();
            stopReason = reason;
            message = detail;
        }
    }

    /// <summary>Starts counting frames and seconds afresh from <paramref name="timestamp"/>; 0 means not emulating yet.</summary>
    private void RestartClock(long timestamp)
    {
        lock (clock)
        {
            framesRun = 0;
            startedAt = timestamp;
        }
    }

    private void AddFrames(int frames)
    {
        lock (clock)
        {
            framesRun += frames;
        }
    }

    private RealtimeState Snapshot()
    {
        var running = thread is not null && Volatile.Read(ref stopReason) is null;
        long frames;
        long started;
        lock (clock)
        {
            frames = framesRun;
            started = startedAt;
        }

        var elapsed = started == 0 ? 0 : Stopwatch.GetElapsedTime(started, running ? Stopwatch.GetTimestamp() : stoppedAt).TotalSeconds;
        return new RealtimeState(running, FramesPerSecond, (ulong)frames, elapsed, running ? null : stopReason, running ? null : message);
    }
}
