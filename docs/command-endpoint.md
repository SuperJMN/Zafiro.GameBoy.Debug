# RetroArch-compatible command endpoint

The server can expose the loaded game's memory to a second program — typically an AI game host such as RetroSharp's `RetroSharp.AI.Mcp` — through a small subset of [RetroArch's Network Command Interface](https://docs.libretro.com/development/retroarch/network-control-interface/). One agent drives the game through this server's MCP tools while the host reads and writes a mailbox in RAM. By default time advances only when a tool runs frames; with [real-time mode](#real-time-mode) the game also runs at its real speed between tool calls.

## Turning it on

The endpoint is off unless asked for. Pass `--command-port <port>`:

```bash
zafiro-gameboy-debug-mcp --command-port 55355
# or, from a checkout:
dotnet run --project src/Zafiro.GameBoy.Debug.Mcp/Zafiro.GameBoy.Debug.Mcp.csproj -- --command-port 55355
```

It binds UDP on `127.0.0.1` only; nothing outside the machine can reach it. The server logs `RetroArch-compatible command endpoint listening on udp://127.0.0.1:<port>` to stderr. An invalid port stops the server at startup.

### A free port per server: `--command-port 0`

With `--command-port 0` the OS picks a free loopback UDP port when the server starts. Use it whenever more than one server may run at once, for example when the server is registered for every agent session: each server gets its own port, a second server does not fail to bind the first one's port, and an AI host started for one session cannot end up reading and writing another session's emulator. It also avoids RetroArch's default port, 55355, when RetroArch is running.

The `get_command_endpoint` tool tells the agent that owns the server which port it got:

```json
{ "enabled": true, "host": "127.0.0.1", "port": 57388 }
```

It answers `{ "enabled": false }` when the server was started without `--command-port`. The agent then starts its AI host against that port, for example `RetroSharp.AI.Mcp --port 57388 --addressing bus`.

## Commands

One command per datagram (several newline-separated commands in one datagram are also accepted, each answered in its own datagram), one reply per datagram, formatted as RetroArch 1.22 does: every reply ends with `\n` except `GET_STATUS CONTENTLESS`. Unknown or malformed commands get no reply, as in RetroArch; a read with an address and a count that cannot be served answers `-1`.

| Command | Reply |
|---------|-------|
| `VERSION` | `1.22.0` — the RetroArch version whose replies the endpoint reproduces. |
| `GET_STATUS` | `GET_STATUS PLAYING gameboy,<rom header title>,crc32=<crc32 of the ROM file, lowercase hex without leading zeros>` while a ROM is loaded; `GET_STATUS CONTENTLESS` otherwise. Unlike RetroArch, the status is always `PLAYING` (never `PAUSED`), the system id is `gameboy` (RetroArch's Gambatte says `game_boy`) and the title is the cartridge header title (RetroArch uses the content file name); the AI host does not parse this reply. |
| `READ_CORE_RAM <hex address> <count>` | `READ_CORE_RAM <address, lowercase hex> <byte> <byte> ...` (bytes as two uppercase hex digits), or `READ_CORE_RAM <address> -1` when the range is not readable. |
| `READ_CORE_MEMORY <hex address> <count>` | `READ_CORE_MEMORY <address, lowercase hex> <byte> <byte> ...`, or `READ_CORE_MEMORY <address> -1 <reason>`, as RetroArch answers it from a core's memory map. This is the command that reaches VRAM, OAM and the I/O registers on RetroArch with Gambatte, so a host written against RetroArch reads the same bytes here. |
| `WRITE_CORE_RAM <hex address> <hex byte> ...` | No reply. |

Addresses may carry a `0x` prefix.

## Addressing

Addresses are **CPU bus addresses**: `C000` is the first byte of WRAM, as RetroArch's FCEUmm core answers on the NES (not 0-based offsets into a memory region, as Gambatte uses). Banked areas (CGB WRAM `D000-DFFF`, cartridge RAM) show the bank the game has currently mapped.

- **Reads** cover the whole bus.
  - `READ_CORE_RAM`: `address + count` must not exceed `0x10000` and `count` must be between 1 and 8192 (so a reply fits in one datagram). Otherwise, or when no ROM is loaded, the reply is `-1`.
  - `READ_CORE_MEMORY` treats the bus as a single memory map region, as RetroArch treats one of a core's descriptors: a count that runs past `FFFF`, or above 8192, is cut short and the reply carries the bytes that fit; a count of 0 answers the address alone. It answers `-1 no memory map defined` when no ROM is loaded and `-1 no descriptor for address` for an address above `FFFF`. Unlike Gambatte's memory map, echo RAM `E000-FDFF` and the unusable `FEA0-FEFF` are readable too, and a read is not cut at the edge of a region such as VRAM.
- **Video memory** reads (VRAM `8000-9FFF`, from the bank `VBK` selects, and OAM `FE00-FE9F`) return the memory's content whatever the PPU or an OAM DMA is doing, through both commands, like `read_memory`, `dump_oam` and the tile map dumps. Through the emulated bus OAM reads `FF` while a DMA runs, and games run it at the start of the vertical blank, close to where frames end and the endpoint serves commands; Gambatte also reads its memory arrays directly.
- **Writes** are accepted only when the whole range lies in VRAM `8000-9FFF`, cartridge RAM `A000-BFFF`, WRAM `C000-DFFF`, OAM `FE00-FE9F` or HRAM `FF80-FFFE`. Other writes (ROM area, which would switch MBC banks; echo RAM; I/O registers; `IE`) are dropped silently. Accepted writes go through the bus like a CPU store, so `A000-BFFF` behaves as the cartridge decides: dropped when its RAM is disabled or absent, and on an MBC3 with an RTC register selected they set that clock register.

## When commands run

Reads and writes never land in the middle of an instruction and never overlap a tool call:

- While no tool is running, the game is paused and commands are answered at once against the memory the last frame left.
- While a tool runs frames or instructions (`run_frame`, `press_buttons`, `run_input_timeline`, `observe_screen`, `observe_execution`, `trace_video_writes`, `run_until_condition`, `continue_until_break`, `step_*`, `trace_until_write*`), pending commands are served at every frame boundary (each 70224 cycles), at the next instruction boundary, from inside the run. A host's heartbeat therefore keeps reaching the game during a 600-frame run.

- While [real-time mode](#real-time-mode) is on, the game runs one frame at a time in the background and commands are served between those frames and at their boundaries, as during a tool run.

A host write is visible to the CPU from the next instruction it executes after the frame boundary.

Every datagram waiting when the endpoint serves is answered in the same go, before the emulator runs again, as RetroArch answers all it has received at a frame boundary. The endpoint also waits up to 2 ms after each datagram for the next one, so a burst a host sends together (for example the reads that rebuild the screen) is one consistent snapshot even when its datagrams arrive a little apart. It gives the emulator back after 10 ms at most, so a host that never stops sending cannot freeze the game; what is still waiting then is served next.

## Host accesses vs. debugging

Endpoint reads and writes are host accesses, like the `write_memory` tool:

- they do not trigger read or write watchpoints, and breakpoints cannot fire on them (the host executes no instructions);
- they are not recorded by `find_last_writer`, `find_last_writers`, `trace_until_write` or `trace_until_write_range`;
- they are not captured by `trace_video_writes`.

## Real-time mode

Without it, emulated time is frozen between tool calls: a companion command the host writes waits until the agent next runs frames, so a host tool that waits for the game to answer (RetroSharp's `companion_stay` gives up after 2 s) times out while the agent thinks, and the game's timing has nothing to do with wall-clock time.

Real-time mode runs the emulator in the background at the Game Boy's own rate, 4194304 / 70224 ≈ 59.73 frames per second, from frame to frame through the same lock the tools take:

- Turn it on at startup with `--realtime` (it waits for `load_rom` and then runs), or at any time with the `start_realtime` tool; `stop_realtime` turns it off and `get_realtime_state` reports it.
- A tool call waits at most for the frame in progress (a few milliseconds), then runs alone: it sees a machine that does not change under it, and a tool that runs frames runs them as fast as ever. The background run resumes when the tool returns. Wall-clock time spent inside tool calls is not made up afterwards.
- Between tool calls the machine keeps running, so two inspecting calls in a row can see different states. Stop real-time mode for step-by-step debugging.
- The run stops by itself when a frame ends early on a breakpoint or a watchpoint, leaving the CPU there; `get_realtime_state` then reports `stopReason: "breakpoint"` or `"watchpoint"`.
- Starting the run works like a debugger's continue: it first runs the instruction at the current PC with breakpoints and watchpoints ignored, then runs as normal, so `start_realtime` after a stop goes on until the next hit. The run resumes the same way after a tool call that moved the machine (it ran instructions or frames, or loaded a ROM or a state): if that tool stopped on a breakpoint, the background run continues past it once the tool returns. Stop real-time mode first to stay on a breakpoint.
- `framesRun` and `elapsedSeconds` count from when the run starts emulating, so time spent waiting for `load_rom` does not lower the frame rate they give.

```bash
zafiro-gameboy-debug-mcp --command-port 55355 --realtime
```

## Pairing with RetroSharp's AI host

1. Start this server with `--command-port 55355` from your MCP client, and `load_rom` the game (for example `samples/emberwick-ai/bin/emberwick-ai.gb` in RetroSharp). When several sessions may each start a server, use `--command-port 0` instead and read the port from `get_command_endpoint`.
2. Start the AI host against the same port:

   ```bash
   RetroSharp.AI.Mcp --manifest samples/emberwick-ai/bin/emberwick-ai.gb.ai.json --port 55355
   ```

   The default `--addressing auto` detects bus addressing by probing the mailbox header; `--addressing bus` skips the probe.
3. For a live companion, add `--realtime` in step 1 (or call `start_realtime`) so the game and the host's tools keep running while the agent thinks.
4. Drive the player with this server's tools. The game sees the host connected as soon as frames run with the host attached, and companion commands and dialogue replies written by the host reach the game at the next frame boundary.

The game decides the host is gone when its heartbeat does not change for a number of frames (180 in RetroSharp's games). The host writes a heartbeat every 500 ms of wall-clock time. In real-time mode that is about 30 frames per heartbeat between tool calls. Inside tool calls this server runs frames as fast as it can, so what matters is how many frames the emulator runs per 500 ms. Release builds of the managed core measured between about 90 and 325 frames per second running Emberwick on two machines, that is between about 45 and 160 frames per heartbeat, inside the limit even during a 600-frame tool call. A machine fast enough to run more than about 360 frames per second would exceed it, and the game would then report the host as disconnected until the next heartbeat lands.
