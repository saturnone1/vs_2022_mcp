# VS MCP Server — Visual Studio 2022 17.12 port

[한국어](README.ko.md) · **English**

> Let AI assistants such as Claude control Visual Studio through the [Model Context Protocol](https://modelcontextprotocol.io/). This is a personal port of [CodingWithCalvin/VS-MCPServer](https://github.com/CodingWithCalvin/VS-MCPServer) that runs on Visual Studio 2022 **17.12** and **.NET 9**.

![License](https://img.shields.io/badge/license-MIT-green)
![.NET](https://img.shields.io/badge/.NET-9-512BD4)
![Visual Studio](https://img.shields.io/badge/Visual%20Studio-2022%2017.12%2B-5C2D91)
![MCP](https://img.shields.io/badge/MCP-HTTP%20%7C%20SSE-7C3AED)

Upstream moved to .NET 10 and the Visual Studio SDK 17.14 line, which broke building and loading on 17.12. This port keeps the tool surface and fixes that.

## Features

The extension hosts an MCP server (default `http://localhost:5050`) exposing about 55 tools:

| Area | Tools |
|---|---|
| Solution | `solution_open/close/info`, `project_list/info`, `startup_project_get/set` |
| Documents | `document_active/list/open/read/write/save/close/cleanup` |
| Editor | `editor_find/goto_line/insert/replace`, `selection_get/set` |
| Build | `build_solution/project/status/cancel`, `clean_solution` |
| Navigation | `find_references`, `goto_definition`, `symbol_document`, `symbol_workspace` |
| Debugger | launch/stop/break/continue, step into/over/out, breakpoints, call stack, locals, evaluate, set variable, status |
| Diagnostics | `errors_list`, `output_list_panes/read/write` |
| Windows | `toolwindow_show/hide`, `window_activate/list` |

### What this port changes

- Retargeted the server and shared library from `net10.0` to `net9.0`; `global.json` pins the .NET 9 SDK line.
- Pinned Visual Studio SDK packages to 17.12 and narrowed the VSIX install target to 17.12+.
- Added an explicit VSIX packaging target and script (`VsixUtil`), excluding Visual Studio-provided assemblies from the payload.
- Replaced the OpenTelemetry dependency with a no-op telemetry shim for load compatibility.
- Writes init logs to `%LOCALAPPDATA%\VS-MCPServer\extension-load.log`; VSIX version `1.0.2`.

## Architecture

```mermaid
flowchart LR
  client[MCP client<br/>Claude Desktop / Claude Code] -- "HTTP :5050 (or legacy SSE)" --> server[MCPServer.Server<br/>MCP server]
  server -- "named pipes<br/>JSON-RPC" --> vs[Visual Studio extension<br/>tool implementations]
```

Projects under `src/`: `CodingWithCalvin.MCPServer` (VSIX), `.Server` (MCP server), `.Shared` (RPC contracts), `.VS2022_17_0` (17.0 package variant).

## Quick start

```powershell
dotnet build src\CodingWithCalvin.MCPServer.slnx -c Release -m:1
# VSIX: src\CodingWithCalvin.MCPServer\bin\Release\VS-MCPServer.vsix
```

Close Visual Studio, install the `.vsix`, then start the server via **Tools > MCP Server > Start Server** (or enable auto-start). Point your MCP client at it:

```json
{
  "mcpServers": {
    "visualstudio": { "type": "http", "url": "http://localhost:5050" }
  }
}
```

Legacy SSE (`"type": "sse"`, `http://localhost:5050/sse`) is still supported. Settings live at **Tools > Options > MCP Server** (auto-start, bind address `localhost`, port `5050`, server name, log level, log retention 7 days). If install or load fails, uninstall the old extension, fully close Visual Studio and reinstall; clear the component model cache if needed.

## Requirements

- Visual Studio 2022 17.12 or later with the *Visual Studio extension development* workload (to build)
- .NET 9 SDK (`global.json`)

## License and provenance

MIT — see [LICENSE](LICENSE). Original work © 2025 Calvin Allen / Coding With Calvin ([VS-MCPServer](https://github.com/CodingWithCalvin/VS-MCPServer)); this repository is a port and is not affiliated with upstream.
