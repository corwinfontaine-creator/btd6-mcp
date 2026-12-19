# protocol/

The shared contract between the C# mod and the TypeScript MCP server (design §5). Both sides test against these files; nothing here is game data (ADR 0006).

- `schema/*.json`: JSON Schema for every Plan's `args`, generated from the server's zod schemas with `z.toJSONSchema`. CI fails when the generated files drift from what is committed.
- `scenarios/*.yaml`: hand-made test worlds. Each has an initial world (**Screen**, **Cash**, **Towers**, prices, flaggable or not, scripted refusals and late callbacks), a list of tool calls, and the expected outcomes. They drive the C# Core tests (FakeWorld), the FakeHost end-to-end job, and, when tagged `live`, the manual live conformance run against the real game.
- `cassettes/*.jsonl`: request and response pairs on the bridge protocol, one JSON object per line, recorded by the C# Endpoint tests from the scenarios and tagged with the protocol minor version. The TS `FakeBridge` replays them; an unmatched request fails the test. CI fails if a cassette changes without a protocol minor bump.

The wire format itself (five endpoints under `/v1/`, the envelope, the error codes) is specified in [docs/design/README.md §2](../docs/design/README.md#2-bridge-protocol-v1). The C# records live in `mod/src/Btd6Mcp.Core/Contract/`, the zod mirror in `server/src/protocol/types.ts`.
