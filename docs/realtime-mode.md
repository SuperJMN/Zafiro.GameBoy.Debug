# Real-time mode

By default the emulated machine is frozen between tool calls: time only moves while a tool runs frames or instructions. That is what you want for step-by-step debugging, but not when something outside the debugger expects the game to keep living. An [AI host attached through the command endpoint](command-endpoint.md) writes a command into the game's RAM and waits for the game to answer; if the agent is thinking and no frames run, the host times out (RetroSharp's `companion_stay` gives up after 2 seconds), and the game's sense of time has nothing to do with the wall clock.

Real-time mode runs the emulator in the background at the Game Boy's own speed, 4,194,304 / 70,224 ≈ 59.73 frames per second, between tool calls.

## Turning it on and off

- At startup: `--realtime`. The run waits for `load_rom` and starts with the game.
- At any time: the `start_realtime` tool. Calling it while the run is on changes nothing.
- `stop_realtime` stops it after the frame in progress.
- `get_realtime_state` reports whether it is running, `framesRun`, `elapsedSeconds` and, once stopped, `stopReason`.

```bash
zafiro-gameboy-debug-mcp --command-port 0 --realtime
```

## How it shares the machine with tools

The background run takes the same lock as the tools, one frame at a time:

- A tool call waits at most for the frame in progress (a few milliseconds), then runs alone. It sees a machine that does not change under it, and a tool that runs frames runs them as fast as ever.
- When the tool returns, the background run resumes. The wall-clock time spent inside the tool is not made up afterwards.
- Between tool calls the machine keeps moving, so two inspecting calls in a row can see different states. Stop real-time mode for step-by-step debugging.
- [Command endpoint](command-endpoint.md) commands are served between background frames and at their boundaries, as during a tool run.

## Breakpoints and watchpoints

- The run stops by itself when a frame ends early on a breakpoint or a watchpoint, leaving the CPU there. `get_realtime_state` then reports `stopReason: "breakpoint"` or `"watchpoint"`.
- Starting the run works like a debugger's *continue*: it first runs the instruction at the current PC with breakpoints and watchpoints ignored, then runs normally. So `start_realtime` after a stop goes on until the next hit, instead of stopping again on the same one.
- The run resumes the same way after a tool call that moved the machine (it ran instructions or frames, or loaded a ROM or a state). If that tool stopped on a breakpoint, the background run continues past it once the tool returns. To stay on a breakpoint, stop real-time mode first.

## Measuring the frame rate

`framesRun` and `elapsedSeconds` count from when the run starts emulating, not from when it was turned on, so time spent waiting for `load_rom` does not lower the rate. `framesRun / elapsedSeconds` is the frame rate it reached, to compare with `targetFps`.

```json
{ "running": true, "targetFps": 59.72750056960583, "framesRun": 597, "elapsedSeconds": 10.0 }
```
