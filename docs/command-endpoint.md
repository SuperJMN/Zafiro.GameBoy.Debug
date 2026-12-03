# RetroArch-compatible command endpoint

The server can expose the loaded game's memory to a second program — typically an AI game host such as RetroSharp's `RetroSharp.AI.Mcp` — through a small subset of [RetroArch's Network Command Interface](https://docs.libretro.com/development/retroarch/network-control-interface/). One agent drives the game through this server's MCP tools while the host reads and writes a mailbox in RAM, and time advances only when a tool runs frames.

## Turning it on

The endpoint is off unless asked for. Pass `--command-port <port>`:

```bash
zafiro-gameboy-debug-mcp --command-port 55355
# or, from a checkout:
dotnet run --project src/Zafiro.GameBoy.Debug.Mcp/Zafiro.GameBoy.Debug.Mcp.csproj -- --command-port 55355
```

It binds UDP on `127.0.0.1` only; nothing outside the machine can reach it. The server logs `RetroArch-compatible command endpoint listening on udp://127.0.0.1:<port>` to stderr. An invalid port stops the server at startup.

## Commands

One command per datagram (several newline-separated commands in one datagram are also accepted, each answered in its own datagram), one reply per datagram, formatted as RetroArch 1.22 does: every reply ends with `\n` except `GET_STATUS CONTENTLESS`. Unknown or malformed commands get no reply, as in RetroArch; a `READ_CORE_RAM` with an address and a count that cannot be served answers `-1`.

| Command | Reply |
|---------|-------|
| `VERSION` | `1.22.0` — the RetroArch version whose replies the endpoint reproduces. |
| `GET_STATUS` | `GET_STATUS PLAYING gameboy,<rom header title>,crc32=<crc32 of the ROM file, lowercase hex without leading zeros>` while a ROM is loaded; `GET_STATUS CONTENTLESS` otherwise. Unlike RetroArch, the status is always `PLAYING` (never `PAUSED`), the system id is `gameboy` (RetroArch's Gambatte says `game_boy`) and the title is the cartridge header title (RetroArch uses the content file name); the AI host does not parse this reply. |
| `READ_CORE_RAM <hex address> <count>` | `READ_CORE_RAM <address, lowercase hex> <byte> <byte> ...` (bytes as two uppercase hex digits), or `READ_CORE_RAM <address> -1` when the range is not readable. |
| `WRITE_CORE_RAM <hex address> <hex byte> ...` | No reply. |

Addresses may carry a `0x` prefix.

## Addressing

Addresses are **CPU bus addresses**: `C000` is the first byte of WRAM, as RetroArch's FCEUmm core answers on the NES (not 0-based offsets into a memory region, as Gambatte uses). Banked areas (CGB WRAM `D000-DFFF`, cartridge RAM) show the bank the game has currently mapped.

- **Reads** cover the whole bus: `address + count` must not exceed `0x10000` and `count` must be between 1 and 8192 (so a reply fits in one datagram). Otherwise, or when no ROM is loaded, the reply is `-1`.
- **Writes** are accepted only when the whole range lies in VRAM `8000-9FFF`, cartridge RAM `A000-BFFF`, WRAM `C000-DFFF`, OAM `FE00-FE9F` or HRAM `FF80-FFFE`. Other writes (ROM area, which would switch MBC banks; echo RAM; I/O registers; `IE`) are dropped silently. Accepted writes go through the bus like a CPU store, so `A000-BFFF` behaves as the cartridge decides: dropped when its RAM is disabled or absent, and on an MBC3 with an RTC register selected they set that clock register.

## When commands run

Reads and writes never land in the middle of an instruction and never overlap a tool call:

- While no tool is running, the game is paused and commands are answered at once against the memory the last frame left.
- While a tool runs frames or instructions (`run_frame`, `press_buttons`, `run_input_timeline`, `observe_screen`, `observe_execution`, `trace_video_writes`, `run_until_condition`, `continue_until_break`, `step_*`, `trace_until_write*`), pending commands are served at every frame boundary (each 70224 cycles), at the next instruction boundary, from inside the run. A host's heartbeat therefore keeps reaching the game during a 600-frame run.

A host write is visible to the CPU from the next instruction it executes after the frame boundary.

## Host accesses vs. debugging

Endpoint reads and writes are host accesses, like the `write_memory` tool:

- they do not trigger read or write watchpoints, and breakpoints cannot fire on them (the host executes no instructions);
- they are not recorded by `find_last_writer`, `find_last_writers`, `trace_until_write` or `trace_until_write_range`;
- they are not captured by `trace_video_writes`.

## Pairing with RetroSharp's AI host

1. Start this server with `--command-port 55355` from your MCP client, and `load_rom` the game (for example `samples/emberwick-ai/bin/emberwick-ai.gb` in RetroSharp).
2. Start the AI host against the same port:

   ```bash
   RetroSharp.AI.Mcp --manifest samples/emberwick-ai/bin/emberwick-ai.gb.ai.json --port 55355
   ```

   The default `--addressing auto` detects bus addressing by probing the mailbox header; `--addressing bus` skips the probe.
3. Drive the player with this server's tools. The game sees the host connected as soon as frames run with the host attached, and companion commands and dialogue replies written by the host reach the game at the next frame boundary.

The game decides the host is gone when its heartbeat does not change for a number of frames (180 in RetroSharp's games). The host writes a heartbeat every 500 ms of wall-clock time, while this server runs frames as fast as it can, so what matters is how many frames the emulator runs per 500 ms. Release builds of the managed core measured between about 90 and 325 frames per second running Emberwick on two machines, that is between about 45 and 160 frames per heartbeat, inside the limit even during a 600-frame tool call. A machine fast enough to run more than about 360 frames per second would exceed it, and the game would then report the host as disconnected until the next heartbeat lands.
