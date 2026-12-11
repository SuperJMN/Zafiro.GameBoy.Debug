# Tool reference

Every tool the server exposes, grouped by purpose. Each entry lists its parameters (with defaults and limits), an example call and an example result. Results shown with `{}` for a field (such as `"registers": {}`) carry the full object described elsewhere in this page; they are elided to keep the examples short.

- [Conventions](#conventions)
- [Session](#session): `load_rom`, `reset`, `get_state`, `save_state`, `load_state`
- [Running](#running): `run_frame`, `step_instruction`, `step_over`, `step_out`, `continue_until_break`, `run_until_condition`
- [Input](#input): `set_joypad`, `press_buttons`, `run_input_timeline`
- [Breakpoints and watchpoints](#breakpoints-and-watchpoints): `set_breakpoint`, `clear_breakpoint`, `list_breakpoints`, `set_watchpoint`, `set_watchpoint_range`, `clear_watchpoint`, `list_watchpoints`
- [CPU and memory](#cpu-and-memory): `read_registers`, `read_memory`, `write_memory`, `disassemble`
- [Symbols](#symbols): `load_symbols`, `resolve_symbol`, `read_symbol`
- [Write tracking](#write-tracking): `find_last_writer`, `find_last_writers`, `trace_until_write`, `trace_until_write_range`
- [Screen and video](#screen-and-video): `capture_screen`, `read_screen_region`, `read_ppu_state`, `dump_oam`, `dump_tilemap`, `dump_tilemaps`, `dump_tileset`
- [Glitch hunting](#glitch-hunting): `observe_screen`, `observe_execution`, `trace_video_writes`
- [Real time and AI hosts](#real-time-and-ai-hosts): `start_realtime`, `stop_realtime`, `get_realtime_state`, `get_command_endpoint`
- [Errors](#errors)

## Conventions

**Addresses** are strings in hexadecimal: `"0xC000"`, `"$C000"` and `"C000"` are the same address. A `BANK:` prefix such as `"01:4000"` is accepted, but tools act on the address the CPU currently sees. Addresses in results are always `"0x"`-prefixed, upper case.

**Everything is bounded.** Every tool that runs the machine or returns a range takes a limit, and limits have a maximum. The common ones:

| Limit | Maximum |
|-------|---------|
| Frames per call (`run_frame`, `press_buttons`, observers, `maxFrames`) | 600 |
| Instructions per `step_instruction` | 10,000 |
| Instructions per run (`continue_until_break`, `step_over`, `step_out`, `run_until_condition`, `trace_until_write*`) | 10,000,000 |
| Bytes per memory read or write, length of a watchpoint or writer range | 4,096 |
| Instructions per `disassemble` | 256 |

**Time stands still between calls.** The machine only runs inside a tool call, unless [real-time mode](realtime-mode.md) is on. Each call runs alone: no other call, background run or command-endpoint access can change the machine under it.

**Timeline.** Results of tools that run or inspect the machine carry a `timeline` with the cumulative `frames`, `cycles` and `instructions` since the ROM was loaded or reset. A frame is 70,224 cycles.

**A ROM must be loaded** before any tool that touches the machine; otherwise the result is a `no_rom_loaded` [error](#errors).

## Session

### load_rom

Loads a Game Boy (`.gb`) or Game Boy Color (`.gbc`) ROM and starts it from the post-boot state. Breakpoints, watchpoints and the write history start empty. Battery saves are not read or written.

| Parameter | Type | Notes |
|-----------|------|-------|
| `path` | string | Required. Path to the ROM file. |

```json
{ "path": "path/to/game.gb" }
```

```json
{ "loaded": true, "romTitle": "GAME", "model": "DMG" }
```

### reset

Restarts the loaded ROM from the post-boot state. No parameters.

```json
{ "reset": true }
```

### get_state

Whether a ROM is loaded, its title and model, whether the CPU is halted, the current PC and the timeline. No parameters.

```json
{ "romLoaded": true, "title": "GAME", "model": "DMG", "halted": false, "pc": "0x0100", "timeline": { "frames": 0, "cycles": 0, "instructions": 0 } }
```

Before a ROM is loaded:

```json
{ "romLoaded": false, "title": null, "model": null, "halted": false, "pc": null, "timeline": { "frames": 0, "cycles": 0, "instructions": 0 } }
```

### save_state

Saves the machine to a file.

| Parameter | Type | Notes |
|-----------|------|-------|
| `path` | string | Required. File to write. |

```json
{ "path": "path/to/state.s0" }
```

```json
{ "saved": true, "path": "path/to/state.s0" }
```

A savestate holds the CPU registers and all CPU-visible RAM and I/O. It does not hold the MBC bank selection or the PPU/APU position inside a frame, so save and load between frames (after `run_frame`, for instance).

### load_state

Restores a file written by `save_state`. Same parameter as `save_state`.

```json
{ "loaded": true, "path": "path/to/state.s0" }
```

## Running

Tools that run the machine stop early on a breakpoint or a watchpoint hit and say so in their result.

### run_frame

Runs whole frames.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `count` | int | 1 | 1–600 |

```json
{ "count": 1 }
```

```json
{ "framesRun": 1, "registers": {}, "hitBreakpoint": false, "timeline": { "frames": 1, "cycles": 70224, "instructions": 17556 } }
```

It may stop before `count` frames when a breakpoint or watchpoint is hit, including a breakpoint at the PC it starts from.

### step_instruction

Runs CPU instructions one at a time and returns the registers and the disassembly of the last one.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `count` | int | 1 | 1–10,000 |

```json
{ "count": 1 }
```

```json
{
  "pcBefore": "0x0100",
  "pcAfter": "0x0101",
  "registers": {},
  "disassembly": "0x0100: NOP",
  "instructionsRun": 1,
  "timeline": { "frames": 0, "cycles": 4, "instructions": 1 }
}
```

### step_over

On a `CALL` or `RST`, runs until execution comes back to the instruction after it. On any other instruction, steps once and reports reason `step`.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `maxInstructions` | int | 100,000 | 1–10,000,000 |

```json
{ "stopped": true, "reason": "step_over", "pc": "0x0103", "registers": {}, "timeline": {}, "instructionsRun": 4 }
```

Reasons: `step_over`, `step`, `breakpoint`, `watchpoint`, `halt`, `maxInstructions`.

### step_out

Runs until the current subroutine returns to its caller.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `maxInstructions` | int | 100,000 | 1–10,000,000 |

```json
{ "stopped": true, "reason": "step_out", "pc": "0x0103", "registers": {}, "timeline": {}, "instructionsRun": 4 }
```

Reasons: `step_out`, `breakpoint`, `watchpoint`, `halt`, `maxInstructions`.

### continue_until_break

Runs until a breakpoint or watchpoint is hit, the CPU halts, or the limit is reached.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `maxInstructions` | int | 1,000,000 | 1–10,000,000 |

```json
{ "stopped": true, "reason": "breakpoint", "pc": "0x0150", "registers": {} }
```

Reasons: `breakpoint`, `watchpoint`, `maxInstructions`, `halt`, `error`.

### run_until_condition

Runs until a [condition](#conditions) becomes true. It is checked at every instruction boundary, starting with the current one.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `condition` | string | | Required. See [conditions](#conditions). |
| `maxInstructions` | int | 1,000,000 | 1–10,000,000 |
| `maxFrames` | int | 120 | 1–600 |

```json
{ "condition": "LY >= 0x90", "maxInstructions": 1000000, "maxFrames": 120 }
```

```json
{
  "stopped": true,
  "reason": "condition",
  "pc": "0x0150",
  "instructionsRun": 9216,
  "framesRun": 1,
  "registers": {},
  "ppuState": { "ly": "0x90", "stat": "0x85" },
  "timeline": {}
}
```

Reasons: `condition`, `breakpoint`, `watchpoint`, `halt`, `maxInstructions`, `maxFrames`.

## Input

Buttons are named `right`, `left`, `up`, `down`, `a`, `b`, `select` and `start` (case does not matter).

### set_joypad

Sets which buttons are held from now on. They stay held across later calls until changed.

| Parameter | Type | Notes |
|-----------|------|-------|
| `buttons` | string[] | Required. The complete set of held buttons; `[]` releases them all. |

```json
{ "buttons": ["right", "a"] }
```

```json
{ "right": true, "left": false, "up": false, "down": false, "a": true, "b": false, "select": false, "start": false, "pressed": ["right", "a"] }
```

### press_buttons

Holds buttons for a number of frames, then releases every button.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `buttons` | string[] | | Required. |
| `frameCount` | int | 1 | 1–600 |

```json
{ "buttons": ["a"], "frameCount": 6 }
```

```json
{ "framesRun": 6, "released": { "pressed": [] }, "registers": {} }
```

### run_input_timeline

Plays a scripted sequence of inputs in one call and can collect evidence at the end of any step. Each step says which buttons are held for how many frames. Every button is released at the end, also when the call fails. This is the tool for reproducible scenarios: load a state, play the timeline, compare.

| Parameter | Type | Limits |
|-----------|------|--------|
| `steps` | step[] | 1–128 steps; at most 3,600 frames in total. |

Each step:

| Field | Type | Notes |
|-------|------|-------|
| `frames` | int | Required, 1–600. |
| `buttons` | string[] | The complete set of buttons held during the step. Default `[]`. |
| `capture` | bool | Add a PNG screen capture at the end of the step. |
| `readRegisters` | bool | Add the CPU registers. |
| `readPpuState` | bool | Add the [PPU state](#read_ppu_state). |
| `dumpOam` | bool | Add the [OAM dump](#dump_oam). |
| `dumpTilemap` | bool | Add a [tile map dump](#dump_tilemap) of `tilemapAddress` (default `0x9800`). |
| `memoryAddress`, `memoryLength` | string, int | Add a memory read (1–4,096 bytes). |

```json
{
  "steps": [
    { "frames": 60, "buttons": ["right"] },
    { "frames": 4, "buttons": ["right", "a"], "capture": true },
    { "frames": 40, "buttons": ["right"], "readPpuState": true, "dumpOam": true, "memoryAddress": "0xC100", "memoryLength": 16 }
  ]
}
```

```json
{
  "framesRun": 104,
  "released": { "pressed": [] },
  "steps": [
    { "index": 0, "framesRun": 60, "totalFrames": 60, "buttons": ["right"], "timeline": {} },
    { "index": 1, "framesRun": 4, "totalFrames": 64, "buttons": ["right", "a"], "screenCapture": { "mimeType": "image/png" }, "timeline": {} },
    { "index": 2, "framesRun": 40, "totalFrames": 104, "buttons": ["right"], "ppuState": {}, "oam": {}, "memory": {}, "timeline": {} }
  ],
  "timeline": {}
}
```

## Breakpoints and watchpoints

Breakpoints and watchpoints are honoured by every tool that runs the machine, and by [real-time mode](realtime-mode.md). Accesses made through `write_memory` or the [command endpoint](command-endpoint.md) do not trigger them.

### set_breakpoint

Stops execution when the PC reaches an address, optionally only when a [condition](#conditions) holds there.

| Parameter | Type | Notes |
|-----------|------|-------|
| `address` | string | Required. |
| `condition` | string | Optional. Empty or `null` means always stop. |

```json
{ "address": "0x1234", "condition": "A == 0x10" }
```

```json
{ "breakpointId": "bp-1", "address": "0x1234", "enabled": true }
```

### clear_breakpoint

| Parameter | Type | Notes |
|-----------|------|-------|
| `breakpointId` | string | Required. The id `set_breakpoint` returned. |

```json
{ "cleared": true }
```

### list_breakpoints

No parameters.

```json
{
  "breakpoints": [
    { "id": "bp-1", "address": "0x0150", "enabled": true, "condition": null },
    { "id": "bp-2", "address": "0xC000", "enabled": true, "condition": "A == 1" }
  ]
}
```

### set_watchpoint

Stops execution when an address is read, written or either.

| Parameter | Type | Default | Notes |
|-----------|------|---------|-------|
| `address` | string | | Required. |
| `mode` | string | `write` | `read`, `write` or `access`. |

```json
{ "address": "0xC000", "mode": "write" }
```

```json
{ "watchpointId": "wp-1", "address": "0xC000", "mode": "write", "enabled": true, "length": 1 }
```

Read watchpoints also fire when the CPU fetches an instruction from the address.

### set_watchpoint_range

Like `set_watchpoint`, for a range of addresses.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `address` | string | | Required. |
| `length` | int | | Required, 1–4,096; the range must end at or before `0xFFFF`. |
| `mode` | string | `write` | `read`, `write` or `access`. |

```json
{ "address": "0x9800", "length": 32, "mode": "write" }
```

```json
{ "watchpointId": "wp-2", "address": "0x9800", "mode": "write", "enabled": true, "length": 32 }
```

### clear_watchpoint

| Parameter | Type | Notes |
|-----------|------|-------|
| `watchpointId` | string | Required. |

```json
{ "cleared": true }
```

### list_watchpoints

No parameters.

```json
{
  "watchpoints": [
    { "id": "wp-1", "address": "0xC000", "mode": "write", "enabled": true, "length": 1 },
    { "id": "wp-2", "address": "0x9800", "mode": "write", "enabled": true, "length": 32 }
  ]
}
```

### Conditions

Conditional breakpoints and `run_until_condition` use one comparison:

```text
<left> <operator> <constant>
```

| Part | Accepted |
|------|----------|
| Left side | 8-bit registers `A B C D E F H L`; 16-bit registers `AF BC DE HL SP PC`; LCD registers `LCDC STAT LY LYC SCX SCY WX WY BGP OBP0 OBP1 VBK`; a byte of memory, `[0xC000]` or `[HL]` (16-bit registers only). |
| Operator | `==` `!=` `<` `<=` `>` `>=` |
| Constant | Decimal or `0x` hexadecimal, `0`–`0xFFFF`. |

Examples: `A == 0x10`, `B != 5`, `HL >= 0xC000`, `LY >= 0x90`, `STAT == 0x85`, `SCX == 4`, `[0xFF80] == 1`, `[HL] < 4`. There is no `&&` or `||`. An invalid condition is rejected when the breakpoint is set or the run starts.

## CPU and memory

### read_registers

No parameters.

```json
{
  "af": "0x01B0", "bc": "0x0013", "de": "0x00D8", "hl": "0x014D", "sp": "0xFFFE", "pc": "0x0100",
  "a": "0x01", "f": "0xB0", "b": "0x00", "c": "0x13", "d": "0x00", "e": "0xD8", "h": "0x01", "l": "0x4D",
  "ime": false,
  "halted": false
}
```

### read_memory

Reads bytes from the CPU address space without side effects.

| Parameter | Type | Limits |
|-----------|------|--------|
| `address` | string | Required. |
| `length` | int | Required, 1–4,096. |

```json
{ "address": "0xC000", "length": 3 }
```

```json
{ "address": "0xC000", "bytesHex": "00 01 02", "bytes": [0, 1, 2], "ascii": "..." }
```

VRAM and OAM reads return their content whatever the PPU or an OAM DMA is doing.

### write_memory

Writes bytes into the CPU address space. The write does not trigger watchpoints and is not recorded as a writer.

| Parameter | Type | Limits |
|-----------|------|--------|
| `address` | string | Required. |
| `bytes` | int[] | Required, 1–4,096 values, each 0–255. |

```json
{ "address": "0xC000", "bytes": [1, 2, 3] }
```

```json
{ "written": true, "address": "0xC000", "length": 3 }
```

### disassemble

Disassembles instructions starting at an address, with the matching symbol when [symbols](#symbols) are loaded.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `address` | string | | Required. |
| `instructionCount` | int | 16 | 1–256 |

```json
{ "address": "0x0150", "instructionCount": 16 }
```

```json
{
  "address": "0x0150",
  "instructions": [
    { "address": "0x0150", "bytes": "3E 01", "text": "LD A, $01", "symbol": null }
  ]
}
```

## Symbols

### load_symbols

Loads a `.sym` file as written by RGBDS, BGB or SameBoy: one `BANK:ADDR Name` or `ADDR Name` per line, `;` and `#` start comments.

| Parameter | Type | Notes |
|-----------|------|-------|
| `path` | string | Required. |

```json
{ "loaded": true, "symbolCount": 1234 }
```

### resolve_symbol

| Parameter | Type | Notes |
|-----------|------|-------|
| `name` | string | Required. |

```json
{ "name": "Player.X", "address": "0xC120", "bank": null }
```

### read_symbol

Reads memory at a symbol's address.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `name` | string | | Required. |
| `length` | int | 1 | 1–4,096 |

```json
{ "name": "Player.X", "address": "0xC120", "bytes": [42], "bytesHex": "2A" }
```

## Write tracking

The server records, for every address, the last instruction that wrote to it since the ROM was loaded. These tools answer "who wrote this byte?". Writes made through `write_memory` or the command endpoint are not recorded.

### find_last_writer

| Parameter | Type | Notes |
|-----------|------|-------|
| `address` | string | Required. |

```json
{ "found": true, "address": "0xC000", "pc": "0x0105", "value": "0x2A", "writeCount": 1 }
```

`pc` is the address of the writing instruction, `value` the byte it wrote and `writeCount` how many writes the address has had.

### find_last_writers

The same for a range.

| Parameter | Type | Limits |
|-----------|------|--------|
| `address` | string | Required. |
| `length` | int | Required, 1–4,096; must end at or before `0xFFFF`. |

```json
{
  "writers": [
    { "found": true, "address": "0x9800", "pc": "0x1234", "value": "0x2A", "writeCount": 1 },
    { "found": false, "address": "0x9801", "pc": null, "value": null, "writeCount": 0 }
  ]
}
```

### trace_until_write

Runs until an address is written.

| Parameter | Type | Limits |
|-----------|------|--------|
| `address` | string | Required. |
| `maxInstructions` | int | Required, 1–10,000,000. |

```json
{ "address": "0xC000", "maxInstructions": 1000000 }
```

```json
{ "stopped": true, "reason": "write", "address": "0xC000", "pc": "0x0105", "value": "0x2A", "instructionsRun": 12, "registers": {}, "timeline": {} }
```

Reasons: `write`, `maxInstructions`.

### trace_until_write_range

Runs until any address in a range is written, and reports which one.

| Parameter | Type | Limits |
|-----------|------|--------|
| `address` | string | Required. |
| `length` | int | Required, 1–4,096. |
| `maxInstructions` | int | Required, 1–10,000,000. |

```json
{ "address": "0x9800", "length": 32, "maxInstructions": 1000000 }
```

```json
{
  "stopped": true,
  "reason": "write",
  "address": "0x9800",
  "length": 32,
  "hitAddress": "0x9812",
  "pc": "0x1234",
  "value": "0x2A",
  "instructionsRun": 4096,
  "registers": {},
  "ppuState": {},
  "disassembly": { "instructions": [] },
  "timeline": {}
}
```

Reasons: `write`, `maxInstructions`.

## Screen and video

### capture_screen

Captures the 160×144 screen as a PNG. By default the image comes back inline, so the agent sees it, and nothing is written to disk.

| Parameter | Type | Default | Notes |
|-----------|------|---------|-------|
| `path` | string | | Optional. Saves the PNG instead. Must be a relative `.png` path inside the server's working directory; absolute paths and `..` are rejected. |
| `includeMetadata` | bool | `false` | With `path`, adds the timeline, registers, PPU state, ROM title and model. |

Inline result (MCP image content):

```json
{ "type": "image", "data": "<base64 PNG>", "mimeType": "image/png" }
```

Saved:

```json
{ "path": "artifacts/frame-120.png", "includeMetadata": true }
```

```json
{
  "width": 160,
  "height": 144,
  "mimeType": "image/png",
  "saved": true,
  "path": "artifacts/frame-120.png",
  "metadata": {
    "timeline": { "frames": 120, "cycles": 8426880, "instructions": 12345 },
    "registers": {},
    "ppuState": {},
    "romTitle": "GAME",
    "model": "DMG"
  }
}
```

### read_screen_region

Reads pixels from a rectangle of the screen as numbers, for exact comparisons that a screenshot cannot give.

| Parameter | Type | Default | Notes |
|-----------|------|---------|-------|
| `x`, `y`, `width`, `height` | int | | Required. The rectangle must fit inside 160×144. |
| `format` | string | `dmg_shades` | See below. |

| Format | Values |
|--------|--------|
| `dmg_shades` | Shades 0–3. Every value up to 1,024 pixels; beyond that, a histogram and one hash per row. |
| `dmg_shades_raw` | Shades 0–3, always every value (a whole frame if asked). |
| `rgb24` | Exact colours, `0x000000`–`0xFFFFFF`, summarised beyond 1,024 pixels like `dmg_shades`. |
| `rgb24_raw` | Exact colours, always every value. |

Use the RGB formats on Game Boy Color games: two different colours can map to the same DMG shade.

```json
{ "x": 0, "y": 0, "width": 160, "height": 32, "format": "dmg_shades" }
```

```json
{
  "x": 0, "y": 0, "width": 160, "height": 32,
  "format": "dmg_shades",
  "pixelCount": 5120,
  "values": null,
  "histogram": { "0": 4700, "1": 300, "2": 120, "3": 0 },
  "rowHashes": ["0x0D58A2C1"],
  "screenToBgTile": { "tileX": 0, "tileY": 0, "tilemapAddress": "0x9800" }
}
```

`screenToBgTile` says which background tile is under the rectangle's top-left pixel, given the current scroll.

### read_ppu_state

The LCD registers, decoded, plus where the PPU is in the frame. No parameters.

```json
{
  "lcdc": "0x91", "stat": "0x85", "mode": 1, "ly": "0x90", "lyc": "0x00",
  "scy": "0x00", "scx": "0x00", "wy": "0x00", "wx": "0x00",
  "bgp": "0xFC", "obp0": "0xFF", "obp1": "0xFF", "vbk": "0xFF",
  "lcdEnabled": true, "spritesEnabled": true, "windowEnabled": false, "backgroundEnabled": true,
  "scanline": 144,
  "dot": 12,
  "timingAuthoritative": true,
  "vBlank": true,
  "renderingActive": false,
  "control": {
    "backgroundWindowEnabled": true,
    "backgroundWindowPriorityEnabled": true,
    "backgroundTilemapAddress": "0x9800",
    "tileDataAddress": "0x8000",
    "windowTilemapAddress": "0x9800",
    "spriteHeight": 8
  },
  "status": { "mode": 1, "modeName": "vblank", "lycEqualsLy": false },
  "timeline": { "frames": 1, "cycles": 70224, "instructions": 17556 }
}
```

`dot` is the position within the current scanline, taken from the PPU's own clock (`timingAuthoritative: true`). On Game Boy Color, LCDC bit 0 means background/window priority rather than "background on", so it is decoded as `backgroundWindowPriorityEnabled`.

### dump_oam

The 40 sprite entries in OAM. No parameters.

```json
{
  "sprites": [
    { "index": 0, "y": 16, "x": 32, "tile": "0x04", "attributes": "0x00", "visible": true }
  ]
}
```

`x` and `y` are the raw OAM values, offset by 8 and 16 from screen coordinates as on the hardware.

### dump_tilemap

One 32×32 background/window tile map, as rows of tile indices.

| Parameter | Type | Default | Notes |
|-----------|------|---------|-------|
| `address` | string | `0x9800` | `0x9800` or `0x9C00`. |

```json
{ "address": "0x9800", "width": 32, "height": 32, "rows": ["00 01 ..."] }
```

### dump_tilemaps

Both tile maps at once, as one consistent snapshot. By default only a SHA-256 hash of each, which is cheap to compare between calls.

| Parameter | Type | Default | Notes |
|-----------|------|---------|-------|
| `includeDetails` | bool | `false` | Also return every row and, on Game Boy Color, the attribute rows from VRAM bank 1. |

The selected VRAM bank (`VBK`) is left as it was.

### dump_tileset

Raw tile data from VRAM, 16 bytes per tile.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `address` | string | `0x8000` | |
| `tileCount` | int | 384 | 1–384 |

```json
{
  "address": "0x8000",
  "tileCount": 16,
  "tiles": [
    { "index": 0, "address": "0x8000", "bytesHex": "00 00 ..." }
  ]
}
```

## Glitch hunting

These tools run many frames in one call and record what happened in each, so a glitch that lasts one frame is not missed between two screenshots. [Investigating screen corruption](investigating-screen-corruption.md) shows how to combine them.

### observe_screen

Runs frames and fingerprints every one of them.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `frameCount` | int | 60 | 1–600 |

```json
{ "frameCount": 120 }
```

Each sample has a `frameOffset`, a SHA-256 hash of the exact RGB frame, how many pixels changed and their bounds, and a compact mask of the 8×8 tile rows that changed. Hashing exact colours rather than DMG shades means a Game Boy Color palette glitch cannot hide. Observation stops, without sampling the unfinished frame, when a breakpoint is hit.

### observe_execution

Like `observe_screen`, but correlates each frame with memory, PPU state, tile maps and video writes, optionally while holding buttons.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `frameCount` | int | 60 | 1–600 |
| `buttons` | string[] | `[]` | Held for the whole run, released at the end. |
| `memoryProbes` | `{ address, length }[]` | `[]` | Up to 16 probes, 64 bytes each, 256 bytes per frame in total. |
| `includePpuState` | bool | `false` | PPU state at the end of each frame. |
| `traceVideoWrites` | bool | `true` | Record video writes, as `trace_video_writes` does. |
| `maxVideoEvents` | int | 1,000 | 1–2,000 |
| `videoKinds`, `ppuRegisters` | string[] | all | Filters, as in `trace_video_writes`. |

```json
{
  "frameCount": 120,
  "buttons": ["right"],
  "memoryProbes": [
    { "address": "0xC000", "length": 16 },
    { "address": "0x9800", "length": 32 }
  ],
  "includePpuState": true,
  "traceVideoWrites": true,
  "maxVideoEvents": 1000,
  "videoKinds": ["vram", "oam", "ppu_register"],
  "ppuRegisters": ["LCDC", "SCX", "SCY", "DMA", "WY", "WX", "VBK"]
}
```

Probes may only cover memory that can be read without side effects: VRAM `8000-9FFF`, cartridge RAM `A000-BFFF`, WRAM and echo RAM `C000-FDFF`, OAM `FE00-FE9F` and HRAM `FF80-FFFE`, each probe within one of them. I/O registers are refused.

The result also has hashes of both tile maps (with Game Boy Color attributes) before and after the run. When there are more video writes than `maxVideoEvents`, the list is cut but the run goes on: compare `videoEventCount` with `videoEventsObserved` and check `videoTraceTruncated`.

### trace_video_writes

Runs frames and records every write that affects the picture: VRAM, OAM (including the 160 writes of each OAM DMA) and the LCD registers. Game Boy games write tiles and sprites straight into memory, so this is the place to see who drew what, and when.

| Parameter | Type | Default | Limits |
|-----------|------|---------|--------|
| `frameCount` | int | 1 | 1–600 |
| `maxEvents` | int | 1,000 | 1–10,000 |
| `kinds` | string[] | all | `vram`, `oam`, `ppu_register`. |
| `ppuRegisters` | string[] | all | `LCDC STAT SCY SCX LYC DMA BGP OBP0 OBP1 WY WX VBK HDMA1`–`HDMA5 BGPI BGPD OBPI OBPD`, by name or address. |
| `buttons` | string[] | `[]` | Held for the whole run, released at the end. |

```json
{ "frameCount": 2, "maxEvents": 1000, "kinds": ["vram", "oam", "ppu_register"], "ppuRegisters": ["LCDC", "SCX", "SCY", "DMA"], "buttons": ["right"] }
```

Each event has its order on the bus, the value, the PC of the writing instruction, the `frameOffset` within the run, the absolute frame, cycle and instruction counters, the VRAM bank when relevant, and the PPU state just before and just after the write. Past `maxEvents` the run continues and the result reports `eventsObserved` and `truncated`.

## Real time and AI hosts

See [real-time mode](realtime-mode.md) and the [command endpoint](command-endpoint.md) for the full picture.

### start_realtime

Runs the game in the background at the Game Boy's own speed (about 59.73 frames per second) between tool calls. Other tools wait for the frame in progress, run alone, and the background run resumes after them. Calling it while it runs changes nothing. No parameters.

```json
{ "running": true, "targetFps": 59.72750056960583, "framesRun": 0, "elapsedSeconds": 0.0003 }
```

### stop_realtime

Stops the background run after the frame in progress. No parameters.

```json
{ "running": false, "targetFps": 59.72750056960583, "framesRun": 51, "elapsedSeconds": 0.848, "stopReason": "stop_requested" }
```

### get_realtime_state

Whether the background run is on, how many frames it has run and in how many seconds, and why it stopped. No parameters.

```json
{ "running": false, "targetFps": 59.72750056960583, "framesRun": 312, "elapsedSeconds": 5.22, "stopReason": "breakpoint" }
```

`stopReason` is `stop_requested`, `breakpoint`, `watchpoint` or `error` (with a `message`), and appears once the run has stopped.

### get_command_endpoint

Where the command endpoint listens, so the agent can start an AI host against it. No parameters.

```json
{ "enabled": true, "host": "127.0.0.1", "port": 57388 }
```

`{ "enabled": false }` when the server was started without `--command-port`.

## Errors

Expected failures come back as a result, not as an exception:

```json
{
  "error": {
    "code": "invalid_address",
    "message": "'zzzz' is not a valid Game Boy address."
  }
}
```

The `code` is stable and meant for programs; the `message` is meant for people. Common codes: `no_rom_loaded`, `rom_not_found`, `invalid_address`, `invalid_length`, `invalid_count`, `invalid_frame_count`, `invalid_max_instructions`, `invalid_condition`, `invalid_breakpoint_condition`, `invalid_button`, `invalid_watchpoint_mode`, `invalid_memory_probe`, `invalid_artifact_path`.
