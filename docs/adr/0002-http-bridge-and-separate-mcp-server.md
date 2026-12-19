# The mod serves a local HTTP API; a separate TypeScript process is the MCP server

The mod exposes plain HTTP and JSON on `127.0.0.1:7643`, guarded by a random token written to `<game>/UserData/btd6-mcp/connection.json`, and a TypeScript stdio MCP server translates MCP tool calls into those requests. Keeping MCP out of the game process means the MCP surface (schemas, descriptions, screenshot overlay, tests) can be built, tested in CI and released without the game installed, and an MCP SDK upgrade never needs a mod rebuild.

## Considered Options

- **Host MCP inside the mod** (a C# MCP SDK under MelonLoader's .NET 6). One process, but it needs NuGet merging into an IL2CPP mod, and CI could not test it.
- **WebSocket** instead of HTTP. Unneeded: long waits such as "wait for the round to end" are single requests with a timeout.
