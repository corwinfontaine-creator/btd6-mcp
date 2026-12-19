# Alt 4: Ports and adapters, with the game behind a two-verb port

Status: proposal (one of several alternatives). Respects ADRs 0001-0008 and uses the terms in `GLOSSARY.md` and the codebase-design vocabulary (module, interface, depth, seam, adapter, leverage, locality).

## 0. The idea in one paragraph

The obvious design gives the mod one HTTP endpoint per MCP tool, and the game adapter one method per tool (`PlaceTower`, `UpgradeTower`, `BuyKnowledge`, ...). That makes the game adapter as wide as the tool surface, so every new feature means more code nobody can test. This design turns that around. **The game sits behind a port with two verbs: `Observe(lenses)` and `Actuate(primitive)`.** Primitives are a small, closed set of **Player Path** verbs. Every behaviour that takes more than one frame (place and wait for the callback, upgrade to 0-0-2, open the Monkey Knowledge screen and press buy, wait for round end) is a **Plan**: a plain C# iterator in a game-free project. It reads observations and yields primitives. **One generic coroutine** in the adapter steps any Plan (ADR 0003). The bridge protocol has the same shape: `observe`, `run(plan)`, `await(ticket)`, not one endpoint per tool. Every other seam (HTTP transport, token file, Open Data API, image processing, clocks) gets its own port with a production adapter and an in-memory adapter. **Shared protocol cassettes**, recorded by the C# tests and replayed by the TS tests, turn the TS-to-mod seam into a contract that both languages check in CI.

```
 Claude ──MCP stdio──▶ TS server ──HTTP /v1──▶ Dispatcher ──▶ FramePump ──▶ Plan (iterator)
                       (ToolCatalog,            (auth, gate,    (main thread,       │ yields
                        Runner, Bridge port)     versioning)     budget, tickets)   ▼
                                                                       GatedWorld ─▶ IGameWorld
                                                                                    ├ GameWorld (IL2CPP)
                                                                                    └ FakeWorld (xUnit)
```

## 1. Module map

Dependency categories follow DEEPENING.md: **(1)** in-process, **(2)** local-substitutable, **(3)** remote but owned, **(4)** true external.

### 1.1 Mod: four projects

| Project | References | Licence | Purpose |
|---|---|---|---|
| `Btd6Mcp.Core` | BCL only (`net6.0`) | GPL-3.0 | All logic: protocol, dispatch, gate, Purchase desk, Plans, pump, affine fit |
| `Btd6Mcp.Host` | Core, BCL | GPL-3.0 | I/O adapters with no game references: HttpListener and TcpListener transports, file secret store, Stopwatch clock |
| `Btd6Mcp.Game` | Core, Host, Mod Helper, Il2Cpp stubs | GPL-3.0 | **The only project that touches IL2CPP**: `GameWorld`, the Plan coroutine, the `BloonsTD6Mod` composition root |
| `Btd6Mcp.Testing` | Core | GPL-3.0 | In-memory adapters: `FakeWorld`, `InMemoryTransport`, `InMemorySecretStore`, `ManualFrameClock`, cassette recorder |

xUnit tests reference Core, Host and Testing, never Game. CI builds Game against `btd6-ci-dependencies` stubs to check that it compiles, and runs nothing from it (ADR 0006).

### 1.2 Mod modules (Core unless noted)

**`IGameWorld` (port, the main seam)**
- Interface:
  ```csharp
  interface IGameWorld {
    Observation Observe(LensSet lenses);           // main thread, one frame, plain DTOs out
    Receipt Actuate(Primitive p);                  // main thread, issues one Player Path input
  }
  ```
  Invariants: both calls happen on the main thread only. Neither returns or keeps an IL2CPP reference (objects are looked up again by Tower Id on every call, ADR 0003). `Actuate` never blocks. Its outcome shows up in a later `Observation.Receipts[id]` (`pending | accepted | rejected(reason)`), filled in by the game's own `Action<bool>` callbacks or by diffing `bridge.actions`.
- Lenses (reads): `screen` (the screen kind, an open popup with its text, transition and loading flags, **mode facts** including `CanGetFlagged()`), `match` (Cash, Lives, Round, Difficulty, Mode, Map, fast forward, auto start), `towers` (each Tower: Tower Id, Tower Type, Tiers, Paragon Degree, Targeting, Abilities with cooldowns, sell value), `tower_types` (every Tower Type, flagged `locked`, base cost and upgrade costs at the current Difficulty), `placement(type, pos)`, `map` (Placement Areas and Track, as polygons and polylines in World Positions), `hero` (Hero Level, XP, Hero Panel state: Geraldo stock, Corvus mana and spells, Rosalia mode), `inventory` (owned Powers and Insta Monkeys), `profile` (Monkey Money, Knowledge Points, owned Monkey Knowledge, XP, Unlocks), `ui(path?)` (the buttons on the active screen: path, interactable, text; used by Purchase Plans and the debug tool), `events(since)` (a ring of Mod Helper hook events: RoundStart, RoundEnd, Victory, Defeat, TowerPlaced/Upgraded/Sold, AbilityCast).
- Primitives (actions), a closed set: `Place(type, pos)`, `Upgrade(id, path)`, `UpgradeParagon(id)`, `Sell(id)`, `SetTargeting(id, targeting)`, `ActivateAbility(id, ability, pos?)`, `Prime(kind ∈ {power, insta, shop_item, spell}, item)`, `Commit(pos)`, `CancelPrime`, `StartRound`, `SetFastForward(bool)`, `SetAutoStart(bool)`, `PressButton(uiPath)`, `OpenMenu(name, arg?)`, `LoadMatch(map, difficulty, mode)`, `ContinueSave(map)`, `Restart`, `QuitToMenu`, `Capture(samplePixels[])`.
- Hides: the whole game. Mod Helper, `InGame.instance.bridge`, `CreateTowerAt` with checks on, the `PrimePower`/`PrimeInsta`/`PrimeTowerShopItem` input modes, `CorvusManager`, `MenuManager`, the button lookup by GameObject path, `ReadPixels`, the KonFuze reads, the interop names still UNCONFIRMED in research §4.
- **Enforcing ADR 0004 by type:** no primitive exists for `AddCash`, `SetRound`, `powerManager.Activate`, `ContinueFromCheckpoint` or a cost override. A Plan cannot express a cheat, because the vocabulary has no word for one.
- Dependency: the game, category **(4) true external**.
- Adapters: **`GameWorld`** (in `Btd6Mcp.Game`, production) and **`FakeWorld`** (in `Btd6Mcp.Testing`: a small scripted model with screens, Cash, Lives, Rounds that advance on `Tick()`, Towers with fake ids, buttons, popups, a Flaggable Mode switch and Purchase prices). A third, **`GatedWorld`**, is a decorator in Core (see `ActionGate`).

**`Plans` (the Plan catalogue)**
- Interface: `IPlanCatalog.Resolve(name, JsonElement args) → PlanSpec | error`. A `PlanSpec` holds `Kind ∈ {Read, Wait, Action}`, `RequiredScreens`, `Lane ∈ {exclusive, shared}` and a factory for `IEnumerable<Step> Run(PlanContext ctx)`. A `Step` is one of `Observe(lenses)`, `Actuate(primitive)`, `Sleep(frames)`, `EndOfFrame`, `Progress(json)`, `Done(json)` or `Fail(error)`. After each step resumes, `ctx.Last` holds the observation or receipt.
- Hides: every multi-step game flow. Diffing Tower Ids to find a new Tower. Upgrading to a target crosspath one Tier at a time, re-checking the price before each Tier. Menu navigation to reach a target screen. Prime then Commit. Settle detection (no transition and no loading for N frames). Wait conditions built on the `events` ring. The Purchase quote and commit sequences.
- Dependencies: `IGameWorld` (through `PlanContext`), `PurchaseDesk`, `AffineFit`, all (1) once the port is injected.
- Adapters: none. This is a deep module, not a seam. It is tested through `FramePump` against `FakeWorld`.

**`FramePump` (job queue, timeouts, tickets)**
- Interface: `Ticket Submit(PlanSpec, args, deadline)` (any thread), `void Pump(TimeSpan budget)` (main thread, from `OnUpdate`), `Task<TicketState> Await(ticket, timeout)` (any thread), `Cancel(ticket)`.
- Hides: the `ConcurrentQueue`, `TaskCompletionSource(RunContinuationsAsynchronously)`, the per-frame time budget, lanes (one exclusive Action Plan at a time, so a second gets `busy`; Reads and Waits share a lane), deadlines measured in frames and wall time, cancellation (`CancelPrime` on cancel if a prime is open), ticket retention (60 s after done), and turning a game exception inside a step into `game_exception`.
- Production stepping: `Pump` advances each runnable Plan by one step per frame and yields to `EndOfFrame` through a hook. In the mod, `Btd6Mcp.Game.PlanCoroutine` is the **one** coroutine, started inside the job when a Plan first needs `EndOfFrame` or `Sleep`. It drives the same iterator (ADR 0003: coroutines start from a job on the main thread).
- Dependencies: `IFrameClock` (2) and `IGameWorld` (4, injected).
- Ports: **`IFrameClock`** with adapters `UnityFrameClock` (Game: `Time.frameCount`, `Time.realtimeSinceStartupAsDouble`) and `ManualFrameClock` (Testing).

**`ActionGate`**
- Interface: `GateDecision Decide(PrimitiveOrPlanKind, ModeFacts)` returns `Allow` or `Refuse(code, reason, mode)`. It also comes as **`GatedWorld : IGameWorld`**, a decorator that runs `Decide` against a fresh `screen` lens **before every action primitive** and returns a `rejected(refused_flaggable_mode)` receipt without touching the game.
- Hides: ADR 0005. Only `CanGetFlagged()` (races, public co-op, Odyssey) blocks Actions. Reads and Waits are never blocked. A Plan that navigates menus into a race lobby is stopped at its first action primitive, so the gate cannot be bypassed by a Plan that forgets to check.
- Dependency: (1). Two adapters at its seam: `GatedWorld(GameWorld)` in production, `GatedWorld(FakeWorld)` in tests, and an ungated `FakeWorld` in gate-free Plan tests.

**`PurchaseDesk`**
- Interface: `Quote Issue(item, price, currency, balance)`, `Redeem(quoteId, observedPrice) → Ok | PriceChanged(newQuote) | Expired | Unknown`.
- Hides: quote ids, a 120 s expiry, one-shot redemption, and the rule that the commit Plan re-reads the price from the game's own UI and compares it with the quote before pressing buy. In-process (1). It is used only by the `purchase` Plan.

**`AffineFit`**
- Interface: `Fit(IReadOnlyList<(Vec2 pixel, Vec2 world)>) → { worldToPixel: [a,b,c,d,e,f], residualPx }`.
- Hides: least squares, rejecting the worst outlier, and the vertical flip of `ReadPixels`. (1). The adapter supplies samples from `GetWorldFromPointer` in the `Capture` receipt (ADR 0008).

**`Dispatcher` (protocol front)**
- Interface: `Task<WireResponse> Handle(WireRequest)`. It takes method, path, headers and body bytes, and returns status, headers and body bytes. It never throws.
- Hides: token check (constant-time compare), protocol version check, routing of the five endpoints in §2, JSON (de)serialisation of DTOs, the error mapping table, plan resolution, the `waitMs` race between a ticket and a timer, and the `screen` header added to every response.
- Dependencies: `ISecretStore` (2), `FramePump`, `IPlanCatalog`.
- Ports: **`ISecretStore`** (`GetOrCreateToken()`) with adapters `FileSecretStore` (Host: writes `{port, token}` to `<game>/UserData/btd6-mcp/connection.json`) and `InMemorySecretStore`.

**`ITransport` (Host)**
- Interface: `Start(Func<WireRequest, Task<WireResponse>> handler, Endpoint)` / `Stop()`.
- Hides: `HttpListener` on `127.0.0.1:7643`, request size limits, the one background thread, and graceful shutdown in `OnApplicationQuit`.
- Dependency: OS sockets (2). Adapters: `HttpListenerTransport`, `TcpLoopbackTransport` (the fallback from research §3.3 for when HTTP.sys registration fails), and `InMemoryTransport` (tests call the handler directly). That is three adapters, so this is a real seam.

**`ModEntry` (Game)**: the composition root. It wires `FileSecretStore`, the transport fallback chain, `Dispatcher`, `FramePump`, `GatedWorld(GameWorld)`, `UnityFrameClock`, and Mod Helper hooks into the `events` ring. `OnUpdate` → `pump.Pump(4 ms)`. Nothing to test.

### 1.3 TS server modules (`packages/server`, MIT)

**`Bridge` (port, the TS side of the seam)**
- Interface: `hello()`, `observe(lenses, args)`, `run(plan, args, {waitMs, confirm?, quoteId?})`, `await(ticket, waitMs)`, `cancel(ticket)`. Each returns `Envelope<T> = {ok: true, screen, data} | {ok: false, screen, error}`. Never throws for protocol errors; throws only `BridgeUnavailable`.
- Dependency: the mod over loopback, category **(3) remote but owned**.
- Adapters: **`HttpBridge`** (production; `fetch`, keep-alive, reads the connection again and retries once on 401 or ECONNREFUSED) and **`CassetteBridge`** (replays `protocol/cassettes/*.jsonl` recorded by the C# tests; an unmatched request is a test failure). A third, **`ScriptedBridge`**, takes programmable responses for edge cases that no cassette covers (a mod that is too old, a ticket that never ends).

**`ConnectionSource` (port)**
- Interface: `resolve() → {baseUrl, token} | NotFound(where looked)`.
- Hides: `BTD6_MCP_TOKEN`/`BTD6_MCP_PORT`, `BTD6_GAME_DIR`, the default Steam library paths, JSON parsing, and re-reading on each connect.
- Dependency: filesystem and env (2). Adapters: `FileConnection` with `EnvConnection` chained in front of it (production), and `StaticConnection` (tests).

**`Runner` (deep module, where Claude's call meets the bridge)**
- Interface: `invoke(spec: ToolSpec, args, ctx: {signal, progress, timeoutSec}) → CallToolResult`.
- Hides: the version handshake (cached `hello`, capability check, so a tool whose plan the mod lacks returns `unsupported_by_mod`), the ticket await loop (≤ 25 s per HTTP request until `timeoutSec`), MCP progress notifications built from `Progress` steps, cancel on `signal`, and mapping protocol error codes to `isError` results with a remediation line ("The game is on `main_menu`; call `start_match` first").
- Dependencies: `Bridge` (3) and `Clock` (port: `SystemClock` / `FakeClock` with `advance()`).

**`ToolCatalog`**
- Interface: a frozen array of `ToolSpec {name, title, description, input: zod, output: zod, annotations, route: {observe: lenses} | {run: plan}, toWire(args), present(data, deps)}`, plus `registerAll(server, runner, deps)`.
- Hides: the zod schemas and descriptions, the annotations (`readOnlyHint`, `destructiveHint` on Purchases, `_meta["anthropic/requiresUserInteraction"]` when the confirm-purchases setting is on), and presentation (text summary plus `structuredContent`).
- Dependency: (1). Not a seam. Its interface is the MCP tool list, tested through an in-memory MCP client.

**`ScreenshotComposer`**
- Interface: `compose(jpeg, fit, {grid, longEdge}) → {image: base64, mime, pxPerWorldUnit}`.
- Hides: `GridOverlay.svg(fit, size)` (pure: picks a world step of 10/20/50 units, labels the axes, lines in World Positions mapped through the fit), resizing to a 1568 px long edge (2576 max), and correcting the fit for the resize.
- Port: **`Raster`** (`metadata(bytes)`, `resizeAndOverlay(bytes, svg, size) → bytes`) with adapters `SharpRaster` (production) and `RecordingRaster` (returns a 1×1 PNG and records the SVG and target size, so tool tests skip the native binary). By DEEPENING sharp is (2) local-substitutable, so this is the weakest port here; see §6.

**`CurrentEvents`**
- Interface: `list({kinds?}) → Event[]` (races, bosses, CT, Odyssey, daily challenges, with start and end times).
- Hides: Open Data API URLs, a 10-minute TTL cache, partial failure (a dead endpoint yields `stale: true` instead of an error), and normalising the fields to glossary terms.
- Port: **`EventsFeed`** (`fetchJson(path)`) with adapters `OpenDataFeed` (production, `data.ninjakiwi.com`) and `FixtureFeed` (hand-made JSON shaped like the real thing, ADR 0006). Category **(4) true external**.

**`main.ts`**: the composition root (`serveStdio`, stderr logging).

### 1.4 Ports at a glance

| Port | Side | Category | Production adapter(s) | In-memory adapter(s) |
|---|---|---|---|---|
| `IGameWorld` | mod | 4 | `GameWorld` (+ `GatedWorld` decorator) | `FakeWorld` |
| `IFrameClock` | mod | 2 | `UnityFrameClock` | `ManualFrameClock` |
| `ISecretStore` | mod | 2 | `FileSecretStore` | `InMemorySecretStore` |
| `ITransport` | mod | 2 | `HttpListenerTransport`, `TcpLoopbackTransport` | `InMemoryTransport` |
| `Bridge` | TS | 3 | `HttpBridge` | `CassetteBridge`, `ScriptedBridge` |
| `ConnectionSource` | TS | 2 | `FileConnection`, `EnvConnection` | `StaticConnection` |
| `EventsFeed` | TS | 4 | `OpenDataFeed` | `FixtureFeed` |
| `Raster` | TS | 2 | `SharpRaster` | `RecordingRaster` |
| `Clock` | TS | 2 | `SystemClock` | `FakeClock` |

Every port has at least one production adapter and one in-memory adapter. No other seams exist. `Plans`, `ActionGate`, `PurchaseDesk`, `AffineFit`, `ToolCatalog` and `GridOverlay` are in-process and are tested directly through their interfaces.

## 2. Bridge protocol (v1)

All requests are `POST` with JSON bodies to `http://127.0.0.1:7643/v1/...`. Every request carries `Authorization: Bearer <token>` and `X-Btd6Mcp-Protocol: 1.<minor>`.

### 2.1 Endpoints

| Endpoint | Body | Purpose |
|---|---|---|
| `/v1/hello` | `{}` | `{protocol: "1.4", mod: "0.1.0", game: "58.2", modHelper: "3.6.15", lenses: [...], plans: [{name, kind}], session: "<boot id>"}` |
| `/v1/observe` | `{lenses: ["match","towers"], args?: {placement: {type, x, y}}}` | A one-frame read job. `{screen, frame, data: {match: {...}, towers: [...]}}` |
| `/v1/run` | `{plan, args, waitMs?: 0..25000, confirm?: bool, quoteId?: string}` | Starts a Plan. If it finishes within `waitMs` the reply is `{status: "done", result}`. Otherwise `{status: "running", ticket, progress?}` |
| `/v1/await` | `{ticket, waitMs: 0..25000}` | Long-poll. `{status: "running"\|"done"\|"failed", progress?, result?, error?}` |
| `/v1/cancel` | `{ticket}` | Cancels between steps and cancels any open prime. `{status: "cancelled"}` |

A response envelope always has `screen: {kind, popup?, transitioning, loading, mode?: {name, flaggable}}`, read in the same frame as the reply. Claude therefore always knows where the game is, even on success.

### 2.2 Long-running and multi-frame work

There is no WebSocket (ADR 0002). Every multi-frame Action and every Wait is a Plan behind a ticket. `run` with `waitMs` returns early for fast Plans (`place_tower` usually takes 2-5 frames). Slow Plans (`await_round_end`, `start_match`) return a ticket, and the TS `Runner` calls `/v1/await` repeatedly. `Progress` steps arrive as `progress` (for example `{round: 14, livesLost: 0}` or `{menu: "MapSelectUI"}`), and the Runner forwards them as MCP progress notifications. Wait deadlines are owned by the Plan (`timeoutSec` arg). Hitting one is `failed{code: "wait_timeout", progress}`, not a transport error. A dropped HTTP connection never cancels a Plan. Only `/v1/cancel` or the deadline does.

### 2.3 Error model

`{ok: false, error: {code, message, retryable, details}}` with these HTTP statuses:

| Code | HTTP | Meaning / details |
|---|---|---|
| `unauthorized` | 401 | Bad or missing token. TS reads the token again once |
| `protocol_mismatch` | 426 | Major differs. `details: {server: "1.4", min: "1.0"}` |
| `bad_request` / `unknown_plan` | 400 / 404 | Schema violation, or a name not in `hello.plans` |
| `wrong_screen` | 409 | `details: {expected: ["in_match"], actual: "main_menu", suggest: "start_match"}` |
| `not_settled` | 503, retryable | Loading or a menu transition (research §3.3). `details: {retryAfterMs}` |
| `unexpected_popup` | 409 | A popup the Plan did not open. `details: {title, body, buttons}`. Never auto-dismissed |
| `busy` | 409, retryable | An exclusive Action Plan is running. `details: {ticket, plan}` |
| `refused_flaggable_mode` | 403 | `details: {mode: "Race", readsAllowed: true}` (ADR 0005) |
| `confirmation_required` | 428 | Purchase phase 1. `details: {quote}` |
| `price_changed` / `quote_expired` | 409 | Phase 2 found a different price, or the quote was too old. `details: {quote?}` |
| `rejected_by_game` | 422 | The game's own check said no: `cannot_place`, `insufficient_cash`, `tier_locked`, `ability_not_ready`, `not_owned`, `insufficient_monkey_money`, ... |
| `wait_timeout` | 200 in ticket | The Plan's own deadline passed |
| `game_exception` | 500 | An exception inside a step. `details: {type, frame}`; the Plan ends |
| `internal` | 500 | A bug in Core |

`wrong_screen` comes from the pump before the first step, checked against `PlanSpec.RequiredScreens`, and again from a Plan whenever an observation shows the screen moved (for example a defeat during `place_tower`).

### 2.4 Versioning

- Major in the path (`/v1`) and the header. Minor changes are additive only: new lenses, new plans, new optional fields, new error codes. TS treats unknown codes as `internal`-like and shows the message.
- `hello.plans` is the capability list. TS registers every tool but answers `unsupported_by_mod` for one whose plan is missing, so one TS release works with an older mod.
- `hello.session` changes every time the mod starts. On a change, TS drops cached `hello`, and tickets from the old session report `failed{code: "mod_restarted"}`.
- Each cassette line carries the protocol version it was recorded at. TS CI replays every cassette whose minor is at or below its own.

## 3. MCP tool surface

`R` = `/v1/observe`, `P` = `/v1/run` with the named plan (kind shown).

| Tool | Purpose | Key params | Route |
|---|---|---|---|
| `get_status` | Screen, Mode, flaggable, versions, whether the mod is reachable | — | `hello` + R `screen` |
| `get_match` | Cash, Lives, Round, Map, Difficulty, Mode, speed and auto-start | — | R `match` |
| `list_towers` | Placed Towers: Tower Id, Tiers, Targeting, Abilities, sell value | `towerId?` | R `towers` |
| `list_tower_types` | Every Tower Type, `locked` flagged, costs at this Difficulty | `includeUpgrades?` | R `tower_types` |
| `get_map` | Placement Areas and Track in World Positions | `simplify?` | R `map` |
| `check_placement` | Whether a Tower Type can stand at a World Position, with the reason | `towerType, x, y` | R `placement` |
| `screenshot` | Image with a World Position grid | `grid?=true, longEdge?` | P `capture` (Read) → `ScreenshotComposer` |
| `get_hero` | Hero, Hero Level, Abilities, Hero Panel state | — | R `hero` |
| `get_profile` | Monkey Money, Knowledge Points, owned Monkey Knowledge, XP, Unlocks, owned Powers and Insta Monkeys | `sections?` | R `profile`,`inventory` |
| `get_current_events` | Races, bosses, CT, Odyssey, dailies from Open Data | `kinds?` | Node only: `CurrentEvents` |
| `get_match_events` | Hook events since a sequence number | `since?` | R `events` |
| `place_tower` | Place a Tower | `towerType, x, y` | P `place_tower` (Action) |
| `upgrade_tower` | Upgrade to a target crosspath, or to Paragon | `towerId, to: "0-0-2" \| "paragon"` | P `upgrade_tower` |
| `sell_tower` | Sell a Tower | `towerId` | P `sell_tower` |
| `set_targeting` | Change Targeting | `towerId, targeting` | P `set_targeting` |
| `use_ability` | Activate an Ability, optionally at a World Position | `towerId, ability, x?, y?` | P `use_ability` |
| `use_hero_panel` | Geraldo shop item, Corvus spell, Rosalia mode, other Hero Panel controls | `control, item?, x?, y?` | P `hero_panel` (prime/commit or press) |
| `use_power` | Use an owned Power | `power, x?, y?` | P `use_power` (Prime → Commit) |
| `place_insta_monkey` | Place an owned Insta Monkey | `towerType, tiers, x, y` | P `place_insta` (Prime → Commit) |
| `start_round` | Start the next Round | — | P `start_round` |
| `set_speed` | Fast forward and auto-start | `fastForward?, autoStart?` | P `set_speed` |
| `wait_for` | Block until something happens | `until: "round_end"\|"match_end"\|"round", round?, timeoutSec≤900` | P `await_*` (Wait) |
| `choose_hero` | Select a Hero and loadout on the hero screen | `hero, skin?` | P `choose_hero` |
| `start_match` | Start a new Match | `map, difficulty, mode, hero?` | P `start_match` |
| `continue_save` | Continue a saved Match on a Map | `map` | P `continue_save` |
| `restart_match` / `quit_match` | Restart, or return to the main menu | — | P `restart` / `quit` |
| `enter_freeplay` | Continue into Freeplay after a win | — | P `freeplay` |
| `continue_after_defeat` | Use the defeat screen's continue; a Purchase if it shows a Monkey Money price | `confirm?, quoteId?` | P `defeat_continue` |
| `purchase` | Monkey Knowledge, Hero, upgrade unlock, Power or Insta Monkey pack, through the game's own buy flow | `item: {kind, id}, confirm: boolean, quoteId?` | P `purchase` |
| `dismiss_popup` | Press a named button on the open popup | `button` | P `press_popup` |
| `ui_inspect` *(debug flag)* | List buttons on the current screen | `path?` | R `ui` |

That is 32 tools from 5 endpoints. In TS, each tool is one `ToolSpec` row: `toWire` maps params to `{plan, args}` or `{lenses}`, and `present` formats the reply. Adding a feature means one Plan in Core, one row in TS and one cassette. `GameWorld` changes only when a feature needs a lens field or a primitive the game adapter does not have yet.

## 4. Usage examples

### (a) CHIMPS, Dart Monkey to 0-0-2, one Round

Numbers are illustrative.

```
Claude → start_match {map: "Tutorial", difficulty: "Hard", mode: "Clicks", hero: "Quincy"}
  TS → POST /v1/run {plan: "start_match", args: {...}, waitMs: 25000}
  mod: pump checks RequiredScreens ⊇ {main_menu, map_select, …}. Plan steps:
       Observe(screen) → Actuate(OpenMenu "MapSelectUI") → Sleep until settled
       → Observe(ui) → Actuate(PressButton map) → … → Actuate(LoadMatch)   [each action passes GatedWorld]
       → Progress {menu: "loading"} … → Observe(screen) == in_match → Done
  ← 200 {status: "running", ticket: "t3", progress: {menu: "loading"}}
  TS → POST /v1/await {ticket: "t3", waitMs: 25000}
  ← 200 {status: "done", result: {map: "Tutorial", mode: "Clicks", round: 6, cash: 650, lives: 1}}
Claude ← "Match started: Monkey Meadow, Hard CHIMPS, Round 6, Cash 650, Lives 1."

Claude → check_placement {towerType: "DartMonkey", x: -40, y: 10}
  TS → POST /v1/observe {lenses: ["placement"], args: {placement: {type: "DartMonkey", x: -40, y: 10}}}
  ← {screen: {kind: "in_match"}, data: {placement: {ok: true, cost: 215}}}

Claude → place_tower {towerType: "DartMonkey", x: -40, y: 10}
  TS → POST /v1/run {plan: "place_tower", args: {...}, waitMs: 3000}
  Plan: Observe(towers,placement) → Actuate(Place) → Observe until receipt != pending
        → diff Tower Ids → Done
  ← {status: "done", result: {towerId: 1, cashAfter: 435}}

Claude → upgrade_tower {towerId: 1, to: "0-0-2"}
  Plan: Observe(towers) shows 0-0-0 → for bottom path ×2: Observe price → Actuate(Upgrade 1, bottom) → await receipt
  ← {status: "done", result: {towerId: 1, tiers: "0-0-2", spent: 360, cashAfter: 75}}

Claude → start_round {}            ← {status: "done", result: {round: 6, started: true}}
Claude → wait_for {until: "round_end", timeoutSec: 300}
  TS → POST /v1/run {plan: "await_round_end", args: {timeoutSec: 300}, waitMs: 25000}
  Plan: Observe(events since s) each 30 frames; Progress {bloonsLeft?, livesLost}
  ← {status: "running", ticket: "t9"} → /v1/await … → {status: "done", result: {round: 6, livesLost: 0, cash: 213, next: 7}}
  (If Defeat fires first: done {ended: "defeat", round: 6}, not an error.)
```

### (b) Monkey Knowledge Purchase, with confirmation

```
Claude → purchase {item: {kind: "monkey_knowledge", id: "MoreCash"}, confirm: false}
  TS → POST /v1/run {plan: "purchase", args: {item}, confirm: false}
  Plan (phase 1, nothing spent): needs main_menu → OpenMenu "KnowledgeMainUI" → settle
       → select the skill through the tree's own click delegate → Observe(ui, profile)
       → read the price from the selected panel; check it is interactable
       → PurchaseDesk.Issue → Fail(confirmation_required)
  ← 428 {error: {code: "confirmation_required",
           details: {quote: {quoteId: "q7", item: "MoreCash", price: 1, currency: "KnowledgePoints",
                             balance: 4, expiresInSec: 120}}}}
Claude ← "Buying 'More Cash' costs 1 Knowledge Point (you have 4). Call again with confirm: true, quoteId: q7."
(Claude asks the user, who agrees.)
Claude → purchase {item: {...}, confirm: true, quoteId: "q7"}
  Plan (phase 2): navigate and select again → read price → PurchaseDesk.Redeem(q7, price)
       → Actuate(PressButton <buy>) → OK on the game's own confirm popup, only if its text names the item
       → Observe(profile) until Knowledge Points drop by the price, or 120 frames pass
  ← {status: "done", result: {item: "MoreCash", spent: 1, balanceBefore: 4, balanceAfter: 3, owned: true}}
```

The `purchase` tool's zod schema makes `confirm` required. The mod refuses `confirm: true` without a valid `quoteId`, so a client that skips TS still cannot spend in one call. If the price moved, the reply is `price_changed` with a fresh quote.

### (c) An Action attempted in a race

```
Claude → place_tower {towerType: "DartMonkey", x: 0, y: 0}
  TS → POST /v1/run {plan: "place_tower", …}
  mod: pump starts the Plan → its first Actuate goes through GatedWorld → Observe(screen).mode.flaggable == true
       → receipt rejected(refused_flaggable_mode) → Plan fails, game untouched
  ← 403 {screen: {kind: "in_match", mode: {name: "Race", flaggable: true}},
         error: {code: "refused_flaggable_mode", message: "Actions are disabled in races, public co-op and Odyssey; reads still work.",
                 details: {mode: "Race", readsAllowed: true}}}
Claude ← isError: "Refused: this is a race (a Flaggable Mode). I can still read the Match, list Towers and take screenshots."
Claude → get_match {}  ← works (Read).
```

## 5. Test strategy at each seam

**Core, through `FramePump` with `FakeWorld` and `ManualFrameClock` (most of the tests).** Each Plan is tested as observable behaviour. Submit, pump N frames, assert the ticket result and what `FakeWorld` recorded as actuated. Cases: placement accepted, rejected for Cash, rejected for terrain; the callback arriving 3 frames late; upgrade to `0-0-2` stopping at a locked Tier; Prime/Commit consuming exactly one owned Power (FakeWorld decrements, and the Plan checks the count); a menu path that gets an unexpected popup; Defeat during `await_round_end`; a deadline in frames; cancel during a prime sending `CancelPrime`. The same scenario files (YAML: initial world, tool steps, expected) are kept as **in-game smoke scripts** that a person runs against the real game, so FakeWorld's guesses get checked against reality whenever a research §4 open question is settled.

**`ActionGate` / `GatedWorld`.** Table tests over `ModeFacts`. Then a property: for every Plan in the catalogue with kind `Action`, running it on a FakeWorld in a Flaggable Mode actuates **zero** action primitives. Reads and Waits still succeed there.

**`PurchaseDesk`.** Expiry, single use, price change, unknown quote, all with `ManualFrameClock`.

**`AffineFit`.** Synthetic transforms (scale, translation, flip, a 5 % outlier) checked for recovery and residual.

**`Dispatcher` + `ITransport`.** One contract suite, parameterised over `InMemoryTransport`, `HttpListenerTransport` and `TcpLoopbackTransport` on an ephemeral loopback port: auth, version mismatch, every error code, a 25 s long-poll cut short, large bodies. This suite also **records the cassettes**: each request and response pair, with FakeWorld, is written to `protocol/cassettes/*.jsonl`. CI fails if regenerated cassettes differ from the committed ones without a protocol minor bump.

**`FileSecretStore`.** Temp directory: creates the file on first run, reuses it after, survives a malformed file by rotating the token.

**`GameWorld`.** No automated tests, by design. It is a projection plus primitive issuing, with no branching beyond null checks. Verified by (1) CI compiling against stubs, (2) the `selftest` Read plan (observe every lens in a private Sandbox Match and check the shapes), and (3) the smoke scripts above.

**TS `Runner` and `ToolCatalog`.** Vitest with `@modelcontextprotocol/client` connected in-memory to the real server built from `CassetteBridge`, `RecordingRaster`, `FixtureFeed`, `StaticConnection` and `FakeClock`. The four flows in §4 run end to end. Tool listing snapshot tests cover names, schemas and annotations. `ScriptedBridge` covers what cassettes cannot easily cover: `mod_restarted`, `unsupported_by_mod`, 401 then a good token, a ticket running past `timeoutSec`, progress notification forwarding, and MCP cancellation sending `/v1/cancel`.

**`HttpBridge`.** Against a tiny `node:http` server in the test that serves cassettes. This tests the real fetch path, keep-alive and retry.

**`ScreenshotComposer`.** `GridOverlay.svg` has snapshot tests on hand-made fits. One `SharpRaster` test composites a generated 64×64 JPEG and checks dimensions and a sampled grid pixel (sharp runs in CI). Everything else uses `RecordingRaster`.

**`CurrentEvents`.** `FixtureFeed` for normalisation, TTL and partial failure. An opt-in `OpenDataFeed` live test (`BTD6_LIVE=1`) is not in CI.

**`ConnectionSource`.** A temp directory and fake env: precedence, missing file message, default Steam path.

Following "replace, don't layer", there are no separate tests for Plan internals, lens DTO builders or zod helpers. The pump, the dispatcher and the MCP client are the test surfaces.

## 6. Trade-offs

**Where leverage is high**
- **`IGameWorld` with two verbs.** About 20 primitives and 12 lenses carry 32 tools. Plans can be combined: `upgrade_tower` to `5-0-2` or `paragon`, `start_match` with a Hero, and Purchase flows for five item kinds are all new Plans with no new IL2CPP code. When a game update renames a class, the fix stays in `GameWorld`, and every Plan and tool is unaffected (locality).
- **Plans as pure iterators.** The hardest logic (callback timing, menu settling, price re-checks, exactly-once consumption) is in Core, tested in milliseconds over thousands of FakeWorld frames, and never needs the game to run in CI.
- **`GatedWorld`.** The Flaggable Mode rule lives in one place and is checked before every action primitive, so adding a Plan cannot reopen the hole. ADR 0004's banned shortcuts cannot be expressed as primitives at all.
- **Cassettes.** One recording checks the C# Dispatcher and replays as the TS fake. Protocol drift breaks a build in CI instead of a session with a user.
- **A generic protocol.** Five endpoints that rarely change. TS and mod releases are decoupled through `hello.plans`.

**Where it is thin, or costs something**
- **`FakeWorld` is a second, simplified BTD6.** It is a large adapter with a small implementation, and it can be wrong about the game: whether callbacks are synchronous, whether popups appear, what prices are. Tests pass on the fake's beliefs. The mitigation is the shared smoke scripts and fixing FakeWorld whenever a research §4 question is answered. Until then, the confidence these tests give is only as good as the fake.
- **`GameWorld` is wide in data even though it is narrow in verbs.** Twelve lens projections are mechanical, untestable IL2CPP code, and most crashes from research #1159 will happen there. Lenses are only computed on request to keep the per-frame cost down, but a Plan that observes too often is a performance bug that FakeWorld cannot show. The pump limits observe frequency for Wait Plans to one every 30 frames.
- **`PressButton(uiPath)` is a weakly typed escape hatch.** Purchases and Hero Panels depend on GameObject paths found with `ui_inspect`. Paths are data in Core, so a layout change is a data fix, but it still breaks after game updates and only smoke scripts catch it. Plans fail closed (`rejected_by_game: ui_changed`) when the text or interactable state is unexpected.
- **Stepping a Plan once per frame adds latency.** A place takes at least 2-3 frames (about 50 ms) where a direct call would take one. That is acceptable for an agent.
- **The `Raster` port is close to a hypothetical seam.** Sharp is local-substitutable and runs in CI. The port is justified only by faster, binary-free tool tests and the 1×1 recording adapter. If that stops mattering, merge `SharpRaster` into `ScreenshotComposer` and drop the port.
- **`ITransport` and `ISecretStore` are shallow.** They exist because there are three transports and the file has to be kept out of tests. Their depth is low, and so is their cost.
- **Two languages, one protocol.** DTOs are written twice (C# records, zod). Cassettes catch shape drift, but not a field that one side ignores. A JSON Schema generated from the C# DTOs could replace the hand-written zod later. For v1 it is left out, to keep the build simple.
