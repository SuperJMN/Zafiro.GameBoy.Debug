using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Zafiro.GameBoy.Debug.Core;

/// <summary>Where a <see cref="RealtimeRunner"/> stands.</summary>
/// <param name="Running">Whether the background run is on.</param>
/// <param name="TargetFps">Frames per second the run aims for: the Game Boy's own rate.</param>
/// <param name="FramesRun">Frames the background run has emulated since it last started.</param>
/// <param name="ElapsedSeconds">Wall-clock seconds since it last started, up to now or to when it stopped.</param>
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
/// <para>While no ROM is loaded the run idles. It stops by itself when a frame ends early on a breakpoint or a
/// watchpoint, leaving the CPU where it stopped for inspection, or when a frame fails.</para>
/// </remarks>
public sealed class RealtimeRunner : IDisposable
{
    /// <summary>The Game Boy's frame rate: a 4.194304 MHz clock over 70224 cycles per frame.</summary>
    public const double FramesPerSecond = 4_194_304d / 70_224d;

    private static readonly long FramePeriod = (long)(Stopwatch.Frequency / FramesPerSecond);

    private readonly IGameBoyDebugSession session;
    private readonly object gate = new();
    private Thread? thread;
    private CancellationTokenSource? cancellation;
    private long framesRun;
    private long startedAt;
    private long stoppedAt;
    private string? stopReason;
    private string? message;
    private bool disposed;

    /// <param name="session">A thread-safe session; see the remarks on <see cref="RealtimeRunner"/>.</param>
    public RealtimeRunner(IGameBoyDebugSession session)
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
                Interlocked.Exchange(ref framesRun, 0);
                startedAt = Stopwatch.GetTimestamp();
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
        while (!token.IsCancellationRequested)
        {
            DebugResult<RunFrameResult> frame;
            try
            {
                frame = session.RunFrame(1);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // An unhandled exception here would take the whole server down.
                StopFromRun("error", exception.Message);
                return;
            }

            if (frame.IsSuccess)
            {
                Interlocked.Add(ref framesRun, frame.Value.FramesRun);
                if (frame.Value.HitBreakpoint || frame.Value.FramesRun < 1)
                {
                    StopFromRun(frame.Value.HitBreakpoint ? "breakpoint" : "watchpoint", null);
                    return;
                }
            }
            else if (frame.Error!.Code != "no_rom_loaded")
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

    private RealtimeState Snapshot()
    {
        var running = thread is not null && Volatile.Read(ref stopReason) is null;
        var ran = running || stopReason is not null;
        var elapsed = !ran ? 0 : Stopwatch.GetElapsedTime(startedAt, running ? Stopwatch.GetTimestamp() : stoppedAt).TotalSeconds;
        return new RealtimeState(running, FramesPerSecond, (ulong)Interlocked.Read(ref framesRun), elapsed, running ? null : stopReason, running ? null : message);
    }
}
