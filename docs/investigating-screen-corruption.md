# Investigating screen corruption

A glitch that lasts one frame (a wrong tile, a sprite in the wrong place, a palette flash, a torn scroll) is easy to miss: by the time you take a screenshot, the next frame has already fixed it. The final state tells you nothing about it. This guide shows how to catch the frame, then the write that caused it, then the instruction behind the write.

The idea: **reproduce, observe in bulk, narrow down, stop at the culprit.** Every step starts from the same savestate, so each run replays exactly the same frames.

## 1. Make it reproducible

Get the game to just before the glitch, by playing with `press_buttons` or `run_input_timeline`, and save:

```json
{ "tool": "save_state", "arguments": { "path": "before-glitch.state" } }
```

If the glitch depends on input, write that input down as a `run_input_timeline` scenario: it holds exactly the same buttons for exactly the same frames every time.

## 2. Find the frame

Watch a few seconds go by, fingerprinting every frame:

```json
{ "tool": "observe_screen", "arguments": { "frameCount": 300 } }
```

Each sample has a `frameOffset`, a hash of the exact RGB frame and the bounds of the pixels that changed. Look for a frame whose hash appears once between two frames that look alike, or a change in a region that should be still.

If you already suspect some memory, use `observe_execution` instead: same frame samples, plus up to 16 memory probes per frame, PPU state, tile map hashes and the video writes, side by side.

```json
{
  "tool": "observe_execution",
  "arguments": {
    "frameCount": 300,
    "buttons": ["right"],
    "memoryProbes": [ { "address": "0xC100", "length": 16 }, { "address": "0x9800", "length": 32 } ],
    "includePpuState": true
  }
}
```

Write down the suspicious `frameOffset`, its hash and changed bounds, the probe bytes around it, and any tile map hash that changes with it.

## 3. Look at the frame

Load the state, run to the frame just before the glitch, and look closely:

```json
{ "tool": "load_state", "arguments": { "path": "before-glitch.state" } }
```

```json
{ "tool": "run_frame", "arguments": { "count": 141 } }
```

Then `capture_screen` to see it, `read_screen_region` with `rgb24_raw` to compare exact pixels, `dump_tilemaps` with `includeDetails` to see the tile maps, `dump_oam` for sprites, `dump_tileset` for tile data and `read_ppu_state` for scroll, window and LCDC.

## 4. Find the write

Load again, run to just before the frame, and record what is written to video memory during it, narrowed to what the glitch touches:

```json
{
  "tool": "trace_video_writes",
  "arguments": { "frameCount": 1, "kinds": ["vram"], "maxEvents": 2000 }
}
```

Each event has the PC of the instruction that wrote, the value, its position in the frame and the PPU state just before and after the write. Check the PPU mode in those snapshots: a VRAM write during rendering, an OAM DMA at the wrong moment or an `SCX` change in the middle of the frame is often the whole story. Filter by register (`"kinds": ["ppu_register"], "ppuRegisters": ["SCX", "SCY"]`) when you suspect scrolling.

For game state in RAM rather than video memory, use `trace_until_write` or `trace_until_write_range` on the address, or `find_last_writer` after the fact.

## 5. Stop at the culprit

With the address or the PC in hand, load once more and stop there:

```json
{ "tool": "set_watchpoint", "arguments": { "address": "0x9812", "mode": "write" } }
```

or

```json
{ "tool": "set_breakpoint", "arguments": { "address": "0x1234", "condition": "LY >= 0x90" } }
```

`continue_until_break`, then `read_registers`, `disassemble` around the PC, `read_ppu_state` to see where the PPU was, and `step_instruction`, `step_over` or `step_out` to follow the code. `run_until_condition` (`LY == 0x40`, `[0xC100] == 0`) gets you to a specific moment without a breakpoint.

## Tips

- On Game Boy Color, compare exact colours (`rgb24`, `rgb24_raw`), not DMG shades: two different colours can map to the same shade and the glitch disappears.
- Memory probes in `observe_execution` are limited to memory that can be read without side effects (VRAM, cartridge RAM, WRAM, OAM, HRAM). For I/O registers, use `includePpuState` or `trace_video_writes`.
- Tool results are capped (`maxEvents`, `maxVideoEvents`). When a result says it was truncated, narrow the frame count or the filters rather than raising the cap.
- `dot` in the PPU state is the PPU's real position within the scanline, so the timing of a write against rendering can be trusted.

## Where these tools come from

They mirror the observability tools of the sibling NES debugger, adapted to how the Game Boy draws:

| NES tool | Game Boy tool | Difference |
|----------|---------------|------------|
| `observe_screen` | `observe_screen` | Hashes exact RGB, so Game Boy Color colours are never folded into the same DMG shade. |
| `observe_execution` | `observe_execution` | Correlates frames, RAM/VRAM/OAM probes, PPU state, both tile maps, input, breakpoints and video writes. |
| `trace_ppu_register_writes` | `trace_video_writes` | The Game Boy has no `$2007`-style data port: tiles and sprites are written straight into VRAM and OAM, so those writes are traced along with the LCD registers. |
| `dump_nametables` | `dump_tilemaps` | Snapshots `$9800` and `$9C00`; Game Boy Color attributes come from VRAM bank 1, and `VBK` is left as it was. |
