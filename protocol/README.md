# protocol/

The shared contract between the C# mod and the TypeScript MCP server (design §5). Both sides test against these files; nothing here is game data (ADR 0006).

- `schema/*.json`: JSON Schema for every Plan's `args`, generated from the server's zod schemas with `z.toJSONSchema`. CI fails when the generated files drift from what is committed.
- `scenarios/*.json`: hand-made test worlds (JSON rather than YAML, so neither side needs a YAML parser). Each has an initial world (**Screen**, **Cash**, **Towers**, prices, flaggable or not, scripted refusals and late callbacks), a list of tool calls, and the expected outcomes. They drive the C# Core tests (FakeWorld), the FakeHost end-to-end job, and, when tagged `live`, the manual live conformance run against the real game.
- `cassettes/*.jsonl`: request and response pairs on the bridge protocol, one JSON object per line, recorded by the C# Endpoint tests from the scenarios and tagged with the protocol minor version. The TS `FakeBridge` replays them; an unmatched request fails the test. CI fails if a cassette changes without a protocol minor bump.

The wire format itself (five endpoints under `/v1/`, the envelope, the error codes) is specified in [docs/design/README.md §2](../docs/design/README.md#2-bridge-protocol-v1). The C# records live in `mod/src/Btd6Mcp.Core/Contract/`, the zod mirror in `server/src/protocol/types.ts`.

## Scenario files

Each file is `{name, description, tags?, world, steps}`. `name` equals the file name.

- `world` is a FakeWorld (`mod/src/Btd6Mcp.Testing/WorldSpec.cs`): `screen`, `popup`, `mode`, `match` (`cash`, `lives`, `gameRound` and `gameEndRound` **0-based as the game reports them**, `roundFrames`, `roundCash`, `leakPerRound`, `profileLevelUpAfterRound` (the Round at whose end the Profile levels up behind the Level Up and Monkey Knowledge pages), ...), `newMatch`, `towerTypes` (an Ability's `target` is `none`, `tower`, `position`, `tower_then_position` or `other`, or follows from its `inputMode` as `AbilityInputs` maps it; beliefs per Ability: `bannedTargetTypes`, `excludesOwner`, `maxTargetTier`, `rangeLimit`, `startCooldownFraction`), `towers` (`paragonDegree` for a Paragon), `track` rectangles, `callbackFrames` (default 3), `scripts` (refuse, delay, never answer or throw on the n-th call of one primitive), `saves`, `maps`, `profile`, `powers`, `instas`, `shelf`, `hero`, `degraded`, `enabled` (capabilities FakeWorld degrades by default, as GameWorld does, that this world turns on, such as `prim.PrimeAbility.RepositionTowerInput`), `lobbyModes`, `lobbyOnOpen`, `stuckMenus` (menu names whose opening never settles until the menus are closed), `loadPopup` (`afterFrames`, `popup`: a popup that appears part-way through the first load).
- A step is one of:
  - `{"call": "<endpoint>", "body": {...}, "expect": {"status": 200, "body": {...}}, "actuated": ["Place"], "save": {"ticket": "/pending/ticket"}}`. `expect.body` is a subset: listed keys must match, `null` means absent or null, arrays match element by element with the same length, and `"<any>"` matches any present value. `actuated` is the exact list of primitives that reached the game during the call. A saved value replaces the string `"$ticket"` in later bodies. Optional `protocolHeader` (default the current protocol version, `ProtocolInfo.Version`; `null` sends none), and, over HTTP only (`"httpOnly": true`), `auth` (`"none"` or `"bad"`) and `path`.
  - `{"world": {"op": "setShelfPrice", "id": "MoreCash", "price": 2}}`: the game changes between calls (`setCash`, `setLives`, `setShelfPrice`, `setDefeatContinuePrice`, `setFlaggable`, `setPopup`, `clearPopup`, `setScreen`, `appendEvent`).
  - `{"frames": 7260}`: time passes with no request (60 frames a second).
- Tags: `design-example` (design §4 a-c); `live`, `live-read` and `live-quote` mark what the manual live conformance run replays against the real game (seam 6).

## Cassette lines

`cassettes/<scenario>.jsonl` holds one line per `call` step, recorded by `EndpointTests` over a real loopback socket:

```json
{"protocol":"1.10","scenario":"...","step":3,"endpoint":"run","protocolHeader":"1.10","auth":"valid","request":{...},"status":200,"response":{...}}
```

`auth` is `valid`, `none` or `bad`; `path` appears only when the step overrode it. The host runs with session `s-test`, mod `0.1.0-test`, game `58.2`. Frames advance only while a request waits on the main thread, so every recording is identical; the tests fail when a recording differs from the committed file. To change the wire: bump `ProtocolInfo.Minor` (and the TS mirror), then re-record with `BTD6_RECORD_CASSETTES=1 dotnet test mod/tests/Btd6Mcp.Core.Tests`.

## FakeHost

`dotnet mod/src/Btd6Mcp.FakeHost/bin/Debug/net10.0/Btd6Mcp.FakeHost.dll --port 7650 --connection-dir <dir> --scenario protocol/scenarios/<name>.json` serves the real Core and Endpoint over FakeWorld. It writes `<dir>/connection.json`, prints one ready line (`{"ready":true,"port":..,"connectionFile":..,"listener":..,"session":"s-test"}`) and serves until stdin closes (`--no-stdin` to ignore stdin). `--clock demand` (default) matches the cassettes; `--clock realtime` runs at 60 frames a second. Test-only endpoints, same token: `POST /v1/_fake/reset {"world": {...}}`, `/v1/_fake/world {"op": ...}`, `/v1/_fake/frames {"n": 60}`, `/v1/_fake/actuated`.

The server's seam-4 tests start it themselves: `dotnet build mod/src/Btd6Mcp.FakeHost -c Release`, then `pnpm test:e2e` in `server/` (`FAKEHOST_DLL` overrides the DLL path). They replay every scenario through `HttpBridge` against its cassette and run design examples (a)-(c) end to end.
