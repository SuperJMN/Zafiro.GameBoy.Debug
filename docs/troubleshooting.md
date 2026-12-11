# Troubleshooting

## The client shows only some of the tools

The server exposes 46 tools. Some MCP clients, Codex among them, first surface only a subset of a server's tools to the model and load the rest on demand. The missing tools are not missing from the server.

1. Check that the client runs the current package: `dnx Zafiro.GameBoy.Debug.Mcp --yes` or `zafiro-gameboy-debug-mcp`. In Codex, `/mcp verbose` shows the command it uses.
2. Ask the agent to search for the tool by its exact name, for example `run_input_timeline` or `capture_screen`.
3. When in doubt, ask the server directly with an MCP inspector (`npx @modelcontextprotocol/inspector dnx Zafiro.GameBoy.Debug.Mcp --yes`) and look at the `tools/list` response.

If `tools/list` has the tool but the client does not show it yet, the server is fine: it is the client's deferred tool discovery.

## An old version keeps running

`dnx` keeps the packages it downloads and may reuse one. To ask for a specific version, write it after the package name: `dnx Zafiro.GameBoy.Debug.Mcp@<version> --yes`. A global install updates with:

```bash
dotnet tool update -g Zafiro.GameBoy.Debug.Mcp
```

## `no_rom_loaded`

Every tool that touches the machine needs `load_rom` first, also after the server restarts: the MCP client may restart the server between sessions, and the loaded ROM, breakpoints and symbols go with it.

## `invalid_artifact_path` from `capture_screen`

A saved capture must go to a relative `.png` path inside the server's working directory. Leave `path` out to get the image inline instead.

## The command endpoint port is taken

`--command-port 55355` fails at startup when another program (RetroArch itself, or a second copy of this server) already uses the port. Use `--command-port 0` to get a free port, and read it with `get_command_endpoint`. See [command endpoint](command-endpoint.md).

## Two inspections in a row disagree

[Real-time mode](realtime-mode.md) is probably on: the game keeps running between tool calls. `stop_realtime` freezes it again.
