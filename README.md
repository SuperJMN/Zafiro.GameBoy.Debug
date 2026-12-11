# Zafiro.GameBoy.Debug

[![NuGet](https://img.shields.io/nuget/v/Zafiro.GameBoy.Debug.Mcp.svg)](https://www.nuget.org/packages/Zafiro.GameBoy.Debug.Mcp)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/LICENSE)

**A Game Boy and Game Boy Color debugger for AI agents.** It is an [MCP](https://modelcontextprotocol.io) server: plug it into Claude Code, Codex, Claude Desktop, VS Code or any other MCP client, and the agent can load a ROM, play it, step through its code, set breakpoints and watchpoints, read and write memory, inspect the PPU, tiles and sprites, and look at the screen.

- **Runs everywhere .NET 10 runs.** The emulator is pure managed C#: no native libraries, one package for Windows, macOS and Linux on x64 and arm64.
- **Deterministic.** Time only advances when a tool runs frames or instructions, and the same inputs give the same frames. Savestates and input timelines make a bug reproducible.
- **Bounded.** Every tool that runs the machine takes an explicit limit (instructions, frames, events), so an agent never hangs the server.
- **Built for visual bugs.** Beyond the classic debugger, it can watch frames go by and tie a glitch on screen to the RAM, VRAM, OAM and LCD-register writes that caused it.
- **Shares the game with an AI host.** An optional [RetroArch-compatible command endpoint](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/command-endpoint.md) lets a second program read and write the game's memory, and [real-time mode](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/realtime-mode.md) keeps the game running at its real speed between tool calls.

## Quick start

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). Add the server to your MCP client; `dnx` downloads and runs the latest version, with nothing to install:

```json
{
  "mcpServers": {
    "gameboy": {
      "command": "dnx",
      "args": ["Zafiro.GameBoy.Debug.Mcp", "--yes"]
    }
  }
}
```

With Claude Code, the same thing from the command line:

```bash
claude mcp add gameboy -- dnx Zafiro.GameBoy.Debug.Mcp --yes
```

Then ask the agent something like *"Load `~/roms/game.gb`, run it for two seconds and show me the screen"*, or *"Find which code writes the player's X position at `$C120`"*.

If you prefer a global install, use the `zafiro-gameboy-debug-mcp` command:

```bash
dotnet tool install -g Zafiro.GameBoy.Debug.Mcp
```

```json
{ "mcpServers": { "gameboy": { "command": "zafiro-gameboy-debug-mcp" } } }
```

The server talks MCP over stdio and writes its logs to stderr.

## What the agent can do

46 tools, grouped by purpose. The [tool reference](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/mcp-tools.md) has every parameter, limit and result.

| Area | Tools |
|------|-------|
| Session | `load_rom`, `reset`, `get_state`, `save_state`, `load_state` |
| Running | `run_frame`, `step_instruction`, `step_over`, `step_out`, `continue_until_break`, `run_until_condition` |
| Input | `set_joypad`, `press_buttons`, `run_input_timeline` |
| Breakpoints and watchpoints | `set_breakpoint`, `clear_breakpoint`, `list_breakpoints`, `set_watchpoint`, `set_watchpoint_range`, `clear_watchpoint`, `list_watchpoints` |
| CPU and memory | `read_registers`, `read_memory`, `write_memory`, `disassemble` |
| Symbols | `load_symbols`, `resolve_symbol`, `read_symbol` |
| Who wrote this? | `find_last_writer`, `find_last_writers`, `trace_until_write`, `trace_until_write_range` |
| Screen and video | `capture_screen`, `read_screen_region`, `read_ppu_state`, `dump_oam`, `dump_tilemap`, `dump_tilemaps`, `dump_tileset` |
| Glitch hunting | `observe_screen`, `observe_execution`, `trace_video_writes` |
| Real time and AI hosts | `start_realtime`, `stop_realtime`, `get_realtime_state`, `get_command_endpoint` |

Breakpoints and `run_until_condition` accept simple conditions such as `A == 0x10`, `LY >= 0x90` or `[HL] < 4`. Screenshots come back as inline PNG images, so the agent sees them directly.

## Command-line options

| Option | Effect |
|--------|--------|
| `--command-port <port>` | Opens the [RetroArch-compatible command endpoint](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/command-endpoint.md) on UDP `127.0.0.1:<port>`. Off by default. `0` picks a free port, which `get_command_endpoint` reports. |
| `--realtime` | Runs the game at its real speed between tool calls from the moment a ROM is loaded. See [real-time mode](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/realtime-mode.md). |

Add them after the package or command name, for example `"args": ["Zafiro.GameBoy.Debug.Mcp", "--yes", "--command-port", "0"]` with `dnx`, or `zafiro-gameboy-debug-mcp --command-port 0 --realtime`.

## Documentation

| Document | What it covers |
|----------|----------------|
| [Walkthrough](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/walkthrough.md) | A first debugging session, tool call by tool call. |
| [Tool reference](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/mcp-tools.md) | Every tool: parameters, limits, results, errors. |
| [Investigating screen corruption](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/investigating-screen-corruption.md) | How to catch a one-frame glitch and find the write behind it. |
| [Command endpoint](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/command-endpoint.md) | Letting a second program (such as RetroSharp's AI host) read and write the game's memory. |
| [Real-time mode](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/realtime-mode.md) | Running the game at real speed between tool calls. |
| [Troubleshooting](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/troubleshooting.md) | Missing tools in the client, stale packages, common errors. |
| [Legacy SameBoy backend](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/legacy-sameboy-backend.md) | The optional native backend kept for comparison; not part of the tool. |

## Limitations

- **No boot ROM.** The game starts from the standard post-boot register state. That is deterministic and fine for debugging, but the boot sequence itself is not emulated.
- **Savestates are frame-level.** They keep the CPU registers and all CPU-visible RAM and I/O, but not the MBC bank selection or the PPU/APU position inside a frame. Save and load them between frames.
- **Simple symbol files.** `.sym` files are read as `BANK:ADDR Name` or `ADDR Name` lines, with `;` or `#` comments (the format RGBDS, BGB and SameBoy write).
- **Single-comparison conditions.** A breakpoint condition is one comparison; there is no `&&` or `||`.
- **Write history is not time travel.** `find_last_writer` and `find_last_writers` only know about writes made since the ROM was loaded.

## Packages

The tool is built on three libraries, also on NuGet, for programs that want to drive the emulator directly:

| Package | Contents |
|---------|----------|
| [`Zafiro.GameBoy.Debug.Mcp`](https://www.nuget.org/packages/Zafiro.GameBoy.Debug.Mcp) | The MCP server, as a .NET tool. |
| [`Zafiro.GameBoy.Debug.Emulator`](https://www.nuget.org/packages/Zafiro.GameBoy.Debug.Emulator) | The managed emulator and its debug session. |
| [`Zafiro.GameBoy.Debug.Core`](https://www.nuget.org/packages/Zafiro.GameBoy.Debug.Core) | Debug-session contracts and models, disassembler, observers, the RetroArch command processor. |
| [`Zafiro.GameBoy.Debug.Symbols`](https://www.nuget.org/packages/Zafiro.GameBoy.Debug.Symbols) | Symbol-file loading and lookup. |

## Building from source

```bash
git clone https://github.com/SuperJMN/Zafiro.GameBoy.Debug.git
cd Zafiro.GameBoy.Debug
dotnet build Zafiro.GameBoy.Debug.slnx
dotnet test Zafiro.GameBoy.Debug.slnx
```

Only the .NET 10 SDK is needed. To point an MCP client at your checkout:

```json
{
  "mcpServers": {
    "gameboy": {
      "command": "dotnet",
      "args": ["run", "--project", "/path/to/Zafiro.GameBoy.Debug/src/Zafiro.GameBoy.Debug.Mcp"]
    }
  }
}
```

Repository layout:

| Path | Contents |
|------|----------|
| `src/Zafiro.GameBoy.Debug.Mcp` | The MCP server: tools, command-line options, command endpoint, real-time runner. |
| `src/Zafiro.GameBoy.Debug.Emulator` | The vendored CoreBoy core and `ManagedGameBoyDebugSession`. |
| `src/Zafiro.GameBoy.Debug.Core` | `IGameBoyDebugSession`, result models, breakpoints, watchpoints, observers, disassembler. |
| `src/Zafiro.GameBoy.Debug.Symbols` | Symbol files. |
| `src/Zafiro.GameBoy.Debug.SameBoy`, `native/`, `scripts/` | The [legacy SameBoy backend](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/docs/legacy-sameboy-backend.md) (not packaged). |
| `tests/Zafiro.GameBoy.Debug.Tests` | Unit and integration tests. The SameBoy tests run only when its native library has been built. |

### Releases

Every commit to `master` is built and published to NuGet by [DotnetDeployer.Fleet](https://github.com/SuperJMN/DotnetDeployer.Fleet), which runs [DotnetDeployer](https://github.com/SuperJMN/DotnetDeployer) with [`deployer.yaml`](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/deployer.yaml); versions come from GitVersion. To pack and publish by hand (needs `NUGET_API_KEY`):

```bash
dnx dotnetdeployer.tool            # add --dry-run to pack without publishing
```

## Credits and license

The emulator is a trimmed, vendored copy of [CoreBoy](https://github.com/davidwhitney/CoreBoy) by David Whitney, itself a C# port of [coffee-gb](https://github.com/trekawek/coffee-gb) by Tomasz Rękawek, both MIT. Only the emulation core is kept: CPU, MMU, PPU, timers, interrupts, sound, serial and cartridge mappers. [THIRD-PARTY-NOTICES.md](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/src/Zafiro.GameBoy.Debug.Emulator/THIRD-PARTY-NOTICES.md), also shipped inside the package, has the full attribution, the license texts and the list of changes. The optional legacy backend links against [SameBoy](https://github.com/LIJI32/SameBoy) by Lior Halphon, which is neither vendored nor distributed.

This project is licensed under the [MIT License](https://github.com/SuperJMN/Zafiro.GameBoy.Debug/blob/master/LICENSE) © José Manuel Nieto ([@SuperJMN](https://github.com/SuperJMN)).
