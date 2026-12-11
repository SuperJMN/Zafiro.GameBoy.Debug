# Walkthrough

A first session, tool call by tool call. In practice you ask the agent in plain words and it makes these calls; seeing them helps to know what to ask for. The examples assume a ROM at `roms/demo.gb` and, optionally, its symbol file `roms/demo.sym` (RGBDS writes one with `rgblink -n`).

The [tool reference](mcp-tools.md) has every parameter and result.

## Load the game and look around

```json
{ "tool": "load_rom", "arguments": { "path": "roms/demo.gb" } }
```

The CPU starts at `0x0100`, the cartridge entry point, with the registers the boot ROM would have left.

```json
{ "tool": "read_registers", "arguments": {} }
```

```json
{ "tool": "disassemble", "arguments": { "address": "0x0100", "instructionCount": 8 } }
```

## Play it

Let the title screen appear, look at it, press Start:

```json
{ "tool": "run_frame", "arguments": { "count": 120 } }
```

```json
{ "tool": "capture_screen", "arguments": {} }
```

```json
{ "tool": "press_buttons", "arguments": { "buttons": ["start"], "frameCount": 6 } }
```

For anything longer, script it. Each step holds a set of buttons for some frames and can capture evidence at its end:

```json
{
  "tool": "run_input_timeline",
  "arguments": {
    "steps": [
      { "frames": 60, "buttons": ["right"] },
      { "frames": 4, "buttons": ["right", "a"], "capture": true },
      { "frames": 40, "buttons": ["right"], "readPpuState": true }
    ]
  }
}
```

Save the state at an interesting moment to come back to it later:

```json
{ "tool": "save_state", "arguments": { "path": "level-1.state" } }
```

## Read the game's variables

With symbols, ask by name:

```json
{ "tool": "load_symbols", "arguments": { "path": "roms/demo.sym" } }
```

```json
{ "tool": "read_symbol", "arguments": { "name": "Player.X", "length": 1 } }
```

Without them, read memory directly. Work RAM starts at `0xC000`:

```json
{ "tool": "read_memory", "arguments": { "address": "0xC000", "length": 16 } }
```

## Stop the code where you want

A breakpoint, then run until it is hit:

```json
{ "tool": "set_breakpoint", "arguments": { "address": "0x0150" } }
```

```json
{ "tool": "continue_until_break", "arguments": { "maxInstructions": 1000000 } }
```

From there, `step_instruction`, `step_over` (runs a whole `CALL`) and `step_out` (runs until the current subroutine returns).

A condition instead of an address, for example the start of the vertical blank:

```json
{ "tool": "run_until_condition", "arguments": { "condition": "LY >= 0x90", "maxFrames": 2 } }
```

## Find out who wrote a value

The player's X position at `0xC120` has the wrong value. Which code wrote it last?

```json
{ "tool": "find_last_writer", "arguments": { "address": "0xC120" } }
```

Or run until the next write, and stop right after it:

```json
{ "tool": "trace_until_write", "arguments": { "address": "0xC120", "maxInstructions": 1000000 } }
```

A watchpoint does the same and stays in place for later runs:

```json
{ "tool": "set_watchpoint", "arguments": { "address": "0xC120", "mode": "write" } }
```

## Look at the graphics

```json
{ "tool": "read_ppu_state", "arguments": {} }
```

```json
{ "tool": "dump_oam", "arguments": {} }
```

```json
{ "tool": "dump_tilemap", "arguments": { "address": "0x9800" } }
```

```json
{ "tool": "dump_tileset", "arguments": { "address": "0x8000", "tileCount": 16 } }
```

Compare part of the screen exactly, for instance the status bar:

```json
{ "tool": "read_screen_region", "arguments": { "x": 0, "y": 0, "width": 160, "height": 16, "format": "rgb24" } }
```

Something flickers for a single frame? See [investigating screen corruption](investigating-screen-corruption.md).
