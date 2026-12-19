# Alternative 1: one endpoint, three tools, plans not calls

Design constraint: the fewest entry points, with the most leverage per entry point.

The obvious design gives every **Action** its own HTTP route and its own MCP tool (`place_tower`, `upgrade_tower`, `sell_tower`, `start_round`, `wait_for_round_end`, `buy_knowledge`, ...), maybe 35 of each. This design has **one HTTP endpoint** (`POST /v1/run`) and **three MCP tools** (`look`, `act`, `purchase`). What crosses both is a **Plan**: an ordered list of **Steps**, run in one main-thread coroutine, followed by an **Observation** of whatever the caller asked to see. Three ideas carry the leverage:

1. **Batching.** One call can start a CHIMPS **Match**, place three **Towers**, upgrade them, start the **Round** and wait for it to end. Claude pays one round trip and one tool description, not twelve.
2. **Goal steps, not click steps.** `goto` names a destination screen (the main menu, a **Match** on a **Map** at a **Difficulty** and **Mode** with a **Hero**, the Monkey Knowledge screen) and the mod plans the route. `tiers: "0-0-2"` names the **Tier** target and the mod issues the upgrades. The route planning and the upgrade planning are pure C#, so they are unit-testable.
3. **Every response carries the screen.** Each response ends with an Observation that always includes `screen` and `mode`, so a call made on the wrong screen comes back with the facts needed to fix it.

All terms in bold come from GLOSSARY.md. "Module", "interface", "depth", "seam", "adapter", "leverage" and "locality" are used as in the codebase-design skill.

---

## 1. Module map

### 1.1 Mod (C#, net6.0, GPL-3.0)

Three projects. Only `Btd6Mcp.Game` references Il2Cpp interop or Mod Helper.

```
Btd6Mcp.Core      no game references; xUnit-testable; ~80% of the mod's behaviour
Btd6Mcp.Game      the IL2CPP adapter + the BloonsTD6Mod entry class; thin
Btd6Mcp.FakeHost  net6 console exe: Core + FakeGame behind the real HTTP endpoint (CI only)
```

The external interface of Core toward Game is one factory and one tick:

```csharp
public static ModCore Create(IGameAdapter game, IFrameHost frames, ConnectionInfo conn);
public sealed class ModCore : IDisposable { public void Tick(); }   // call from OnUpdate only
```

The Melon entry class is about 30 lines. `OnApplicationStart` calls `ModCore.Create(new Il2CppGame(), new MelonFrameHost(), ConnectionInfo.LoadOrCreate(userDataDir))`, `OnUpdate` calls `core.Tick()`, `OnApplicationQuit` calls `Dispose`, and the Mod Helper hooks (`OnRoundEnd`, `OnVictory`, `OnDefeat`, `OnTowerPlaced`, ...) forward to `Il2CppGame.Record(GameEvent)`.

#### Core modules

| Module | Interface | Hides | Dependencies (DEEPENING category) | Adapters |
|---|---|---|---|---|
| **BridgeHost** | `Start(ConnectionInfo, IPlanRunner)`, `Dispose()` | HttpListener on 127.0.0.1:7643 with fallback to `localhost`, then to a `TcpListener` mini-server; the token check (constant-time compare); the protocol-version check; JSON (System.Text.Json); NDJSON response framing and flushing; cancellation when the client disconnects | HttpListener / TcpListener: **local-substitutable** (a real loopback socket in tests) | Internal seam `IListener`: `HttpListenerAdapter` and `TcpListenerAdapter`, which are the two production fallbacks |
| **PlanRunner** (the deep module) | `IAsyncEnumerable<Line> Run(Plan plan, CancellationToken ct)`, callable from any thread | The main-thread job queue (`ConcurrentQueue` + `TaskCompletionSource` with `RunContinuationsAsynchronously`), the per-frame budget, the deadlines, serializing **Actions** (one acting Plan at a time; read-only Plans interleave), label binding (`"$d1"`), expanding Steps into Primitives, the Action gate, waits, the Purchase quote protocol, error mapping and building the Observation | IGameAdapter: **true external** (fake). IFrameHost: **true external** (manual frames) | — |
| ↳ Gate | `Verdict Decide(StepKind kind, ModeFacts mode)` | The rule from ADR 0005: reads are always allowed; an **Action** is refused when `mode.canGetFlagged`; a `goto` whose target is a race, Odyssey or public co-op lobby is refused before it is entered | in-process | — |
| ↳ Navigator | `Route Plan(ScreenId from, Destination to)` | The screen graph (main menu, Monkey Knowledge, Heroes, powers shop, in **Match**, victory, defeat, pause) and its edges (`closeAll`, `startGame`, `continueSave`, `restart`, `quitToMenu`, `freeplay`, `openKnowledge`, `back`, ...), plus the guards (start only from a settled main menu, check `savedMap` first, the 58.0 `ReturnToMainMenu` workaround as the edge used from victory and defeat) | in-process | — |
| ↳ TierPlanner | `IReadOnlyList<UpgradeStep> Plan(Tiers now, Tiers target, PathOrder? order)` | Expanding `0-0-2` into upgrades; crosspath legality as a pre-check (the game's own `CanUpgradeTower` is still final); Paragon as tier 6 | in-process | — |
| ↳ QuoteBook | `Quote Issue(PurchaseKey, PriceFacts)`, `Check Redeem(quoteId, PriceFacts now)` | Quote ids, expiry (120 s), matching price and currency, refusing a stale price | in-process + IClock (via IFrameHost) | — |
| ↳ Observer | `Observation Build(Selector, IGameAdapter)` | Choosing which Facts to read, shaping DTOs, the "always" fields | in-process | — |
| ↳ AffineFit | `Affine Fit(IReadOnlyList<(Vec2 world, Vec2 px)>)` | Least-squares world→pixel fit plus residual | in-process | — |
| ↳ ErrorMap | `BridgeError Map(Exception or GameRefusal)` | Turning adapter exceptions and game refusals into the closed code set (§2.4) | in-process | — |

The ↳ modules are **internal seams** of PlanRunner. They have their own tests, but they are not part of PlanRunner's interface. Callers see only `Run(plan)`.

#### The game seam: `IGameAdapter`

This is the only seam that the IL2CPP world crosses. Everything that crosses it is a plain .NET record. No Il2Cpp type, Unity type or `Il2CppSystem.String` appears in its signatures.

```csharp
public interface IGameAdapter
{
    ScreenFacts Screen();                    // ScreenId, IsTransitioning, InMatch, ModeFacts; cheap, never throws
    Facts Read(FactSet want);                // Match, Towers, TowerTypes, HeroPanel, Profile, Placement(typeId, pos), Prices(key)
    Receipt Do(Primitive p);                 // starts one Player Path input; returns at once
    Settle Poll(Receipt r);                  // Pending | Done(PrimitiveResult) | Refused(code, detail)
    IReadOnlyList<GameEvent> DrainEvents();  // RoundEnded, Victory, Defeat, TowerPlaced(id), TowerSold(id, refund), ...
}
```

`Primitive` is a closed union of Player Path inputs, each the smallest thing the game's own UI does:

`Place(typeId, pos)`, `Upgrade(towerId, path)`, `UpgradeParagon(towerId)`, `Sell(towerId)`, `SetTargeting(towerId, targeting)`, `UseAbility(towerId, abilityId, pos?)`, `PanelAction(towerId, actionId, pos?)`, `PrimePower(powerId)`, `PrimeInsta(instaKey)`, `PrimeShopItem(towerId, itemId)`, `CommitAt(pos)`, `CancelPrime()`, `StartRound()`, `SetFastForward(bool)`, `SetAutoStart(bool)`, `Edge(edgeId, args)` (one menu transition: a button invoke, `LoadGame`, `RunRestart`, ...), `PressBuy(PurchaseKey)`, `Capture(maxLongEdge)`.

The adapter is deliberately shallow: about 18 primitives, each a few lines of game calls. Every decision about *whether*, *in what order*, *how long to wait* and *what to report* is made in Core. Look-ups by `ObjectId` happen inside each `Do`, `Poll` and `Read`, and no Il2Cpp reference is cached between frames (ADR 0003).

| Port | Production adapter | Test adapter | Why two adapters are real |
|---|---|---|---|
| `IGameAdapter` | `Il2CppGame` (Btd6Mcp.Game) | `FakeGame` (Core.Tests and FakeHost): an in-memory game with screens, **Cash**, **Lives**, **Towers**, a scripted round clock, a programmable `canGetFlagged`, prices and refusals | The game cannot load in a test; FakeGame also powers FakeHost, so the TS end-to-end tests run against real Core |
| `IFrameHost` (`Start(IEnumerator<Yield>)`, `double Now`) | `MelonFrameHost`: `MelonCoroutines.Start`, where `Yield.EndOfFrame` maps to `WaitForEndOfFrame` | `ManualFrames`: the test calls `Step(n)` and advances time deterministically | Wait and timeout tests need control over frames and time |

#### Game modules (Btd6Mcp.Game)

| Module | Interface | Hides |
|---|---|---|
| `Il2CppGame : IGameAdapter` | the port above | Everything below; the guard that returns `ScreenFacts{Busy}` while `InGame.instance`/`Game.instance` is null or `MenuManager.IsTransitioning` |
| ScreenProbe | internal | `MenuManager.GetCurrentMenuName()`, the victory and defeat screen types, `InGameData.CurrentGame` → `ModeFacts` (`CanGetFlagged()`, `IsAccountFlagged()`, gameType, event id) |
| Readers (Match, Towers, TowerTypes, HeroPanel, Profile) | internal | `InGame.instance.bridge`, `GameModel` sets, `Btd6Player.Data`; every read converts to DTOs on the spot; locked **Tower Types** carry `locked: true` |
| Primitives | internal | `bridge.CreateTowerAt` (checks on, no cost override), `UpgradeTower`/`UpgradeTowerParagon`, `SellTower`, `SetTargetType`, `Ability.Activate(false)`, `InputManager.PrimePower/PrimeInsta/PrimeTowerShopItem`, `CorvusManager.CastSpell`, `StartRound`, `TimeManager.FastForwardActive`, `SetAutoPlay`, the screens' own `onClick.Invoke()` for buy buttons |
| Capture | internal | The `ReadPixels` back-buffer grab at end of frame, the JPG encode, sampling `GetWorldFromPointer` at 9 screen points (Core's AffineFit fits them) |

`Il2CppGame` never contains a banned path from ADR 0004. A review rule enforces that: the Game project has an analyzer-style test (a grep in CI) that fails on `AddCash`, `SetRound`, `ignorePlacementChecks: true`, `costOverride`, `powerManager.Activate`, `ContinueFromCheckpoint`, `ConsumeInstaTower`, `Save(`.

### 1.2 TS server (Node, MIT)

| Module | Interface | Hides | Dependencies (category) | Adapters |
|---|---|---|---|---|
| **ToolSurface** | `registerTools(server, deps: { bridge, openData, settings })` | Three zod 4 schemas and their descriptions, annotations, compiling tool arguments into a Plan, turning NDJSON lines into MCP progress notifications, final `content` (text plus image) and `structuredContent` | Bridge, OpenData (ports), Vision (in-process) | — |
| ↳ Compiler | `compile(tool, args, settings): Plan` | Default selectors (`act` always sees `match` and the touched Towers), the implicit `goto` before a Purchase, the rule that `purchase` without `confirm` becomes a quote-only Plan, clamping wait timeouts to `BTD6_MCP_MAX_WAIT_MS` | in-process | — |
| ↳ Render | `render(final: Final, events?): ToolResult` | Compact text summaries per Step, the error-to-hint text, merging Open Data events into `look` | in-process | — |
| **Bridge** (port) | `run(plan, { signal, onLine }): Promise<Final>` | Finding `connection.json` (`BTD6_GAME_DIR`, the default Steam path, `BTD6_MCP_TOKEN`/`PORT` overrides), re-reading it on reconnect, fetch plus NDJSON streaming, the `hello` version check, mapping "connection refused" to `game_not_running` | The mod: **remote but owned** → ports & adapters | `HttpBridge` (prod); `FakeBridge` (tests: replays golden transcripts or runs a scripted TS fake) |
| **OpenData** (port) | `events(kinds?): Promise<EventSummary[]>` | `data.ninjakiwi.com/btd6/{races,bosses,ct,odyssey,challenges/filter/daily}`, a 10-minute cache, timeouts, partial-failure reporting | Ninja Kiwi: **true external** | `NkOpenData` (fetch); `FixtureOpenData` (hand-made JSON shaped like the API, no copied data) |
| **Vision** | `overlayGrid(jpeg, affine, { step, longEdge }): Promise<{ image, legend }>` | sharp resize to a 1568 px long edge, an SVG grid of **World Position** lines and labels drawn through the affine, the residual warning | sharp: **in-process** (runs for real in CI) | — |
| main.ts | composition root | `serveStdio(createServer)`, env settings, stderr logging | — | — |

The deletion test: deleting ToolSurface would spread schema, compile and render logic across three tool handlers. Deleting Bridge would put connection discovery and NDJSON into every handler. Deleting Vision would push grid math into Render. Each module earns its keep. There is no per-tool module, because there are only three tools.

---

## 2. Bridge protocol

### 2.1 Transport

- **One endpoint:** `POST http://127.0.0.1:7643/v1/run`. There is no other route. A health check is a Plan with no Steps.
- **Auth:** `Authorization: Bearer <token>` from `<game>/UserData/btd6-mcp/connection.json` (`{ "port": 7643, "token": "<hex>" }`). A missing or wrong token gets `401`, an empty body and no Plan parsing.
- **Request:** `Content-Type: application/json`, the Plan below.
- **Response:** `200`, `Content-Type: application/x-ndjson`, chunked. One JSON object per line, flushed as each happens. The last line is always `final`.
- **HTTP status is only for transport-level failure:** `401` unauthorized, `400` a Plan that is not valid JSON or fails schema checks (the body is one `final` line with `bad_plan`), `409` an unsupported major version, `503` an acting Plan is already running (`retryAfterMs` in the body). Anything that goes wrong *inside* a running Plan is a `200` with a `step` line carrying `ok: false`.

### 2.2 Plan (request)

```jsonc
{
  "v": 1,                                  // protocol major; minor features are found via hello.caps
  "id": "c0a8-17",                         // client correlation id, echoed in every line
  "steps": [                               // run in order; stop at the first failure unless "continueOnError"
    { "goto": { "match": { "map": "MonkeyMeadow", "difficulty": "Hard", "mode": "Clicks", "hero": "Quincy" } } },
    { "place": { "type": "DartMonkey", "at": [-40, 12] }, "as": "d1" },
    { "tower": { "id": "$d1", "tiers": "0-0-2", "targeting": "Strong" } },
    { "round": { "start": true, "fastForward": true } },
    { "wait": { "for": "roundEnd", "timeoutMs": 120000 } }
  ],
  "see": ["match", "towers", "screenshot"],   // what the final Observation includes
  "continueOnError": false,
  "deadlineMs": 180000                     // whole-Plan wall clock; the mod cancels at the next yield
}
```

**Step kinds** (the whole vocabulary; each key names the kind):

| Step | Fields | Expands to Primitives | Action? |
|---|---|---|---|
| `goto` | `{ menu }` \| `{ knowledge }` \| `{ heroes }` \| `{ shop }` \| `{ match: { map, difficulty, mode, hero?, loadout? , onSave: "refuse"\|"continue"\|"overwrite" } }` \| `{ restart }` \| `{ freeplay }` | Navigator's route of `Edge`s | yes |
| `place` | `type`, `at`, `as?` | `Read(Placement)` pre-check, `Place`, a wait for `TowerPlaced`, a diff of ids | yes |
| `check` | `type`, `at` | `Read(Placement)` only | no |
| `tower` | `id`, `tiers?` (`"0-0-2"`, or `"paragon"`), `order?`, `targeting?`, `sell?` | TierPlanner's `Upgrade`s with a price check before each; `SetTargeting`; `Sell` | yes |
| `ability` | `tower`, `ability` (id or index), `at?` | `UseAbility` | yes |
| `panel` | `tower`, `action` (id from the `heroPanel` Observation), `at?` | `PanelAction`, or `PrimeShopItem` + `CommitAt` for Geraldo, or `CastSpell` for Corvus | yes |
| `power` | `id`, `at?` | `PrimePower` + `CommitAt` (+ `CancelPrime` on failure) | yes |
| `insta` | `type`, `tiers`, `at` | `PrimeInsta` + `CommitAt` | yes |
| `round` | `start?`, `fastForward?`, `autoStart?` | `StartRound`, `SetFastForward`, `SetAutoStart` | yes |
| `wait` | `for`: `roundEnd` \| `matchEnd` \| `round` (with `n`) \| `screen` (with `screen`) \| `settled`; `timeoutMs` (≤ 600000) | none; the Plan coroutine yields frames and watches `DrainEvents` | no |
| `buy` | `item` (`PurchaseKey`), `confirm?`, `quote?` | `Read(Prices)`; with a valid quote, `PressBuy` and a check of the balance | yes (a **Purchase**) |

`PurchaseKey` is one of `{ knowledge: id }`, `{ hero: id }`, `{ upgrade: { tower, path, tier } }`, `{ power: id, qty }`, `{ insta: ... }`, `{ continueAfterDefeat: true }`. Continuing after defeat costs **Monkey Money**, so it is a **Purchase**, not a `goto` edge.

**Labels:** `as: "d1"` binds a Step's result (a new **Tower Id**) for later Steps in the same Plan as `"$d1"`. Labels never outlive the Plan.

**Selectors** (`see`): `screen`, `mode` (always included), `match` (**Round**, **Cash**, **Lives**, **Difficulty**, **Mode**, speed, auto-start), `towers` (all, or `{ towers: [ids] }`: type, Tiers, **Targeting**, **Abilities** with cooldowns, sell value, upgrade prices; **Hero Level** for the **Hero**), `towerTypes` (every **Tower Type** with cost at this **Difficulty**, `locked`, Upgrade Path prices and locks), `heroPanel` (the actions the **Hero Panel** offers now, read live: Geraldo stock and prices, Corvus spells and mana, Rosalia modes, ...), `map` (**Placement Area** kinds sampled on a grid, **Track** polylines), `profile` (**Monkey Money**, Knowledge Points, owned **Monkey Knowledge**, XP, **Unlocks**, owned **Powers** and **Insta Monkeys**, `accountFlagged`), `screenshot`.

### 2.3 Lines (response)

```jsonc
{"t":"hello","id":"c0a8-17","v":1,"minor":3,"mod":"1.0.0","game":"58.2","modHelper":"3.6.15",
 "caps":["goto","place","check","tower","ability","panel","power","insta","round","wait","buy"]}
{"t":"step","i":0,"ok":true,"kind":"goto","took":5230,"result":{"screen":"inMatch"}}
{"t":"step","i":1,"ok":true,"kind":"place","result":{"towerId":7,"label":"d1","cost":230,"cash":620}}
{"t":"progress","i":4,"round":1,"lives":100,"cash":655,"elapsedMs":8000}   // every 2 s during waits and long gotos
{"t":"step","i":4,"ok":true,"kind":"wait","result":{"reached":"roundEnd","round":1}}
{"t":"final","id":"c0a8-17","completed":5,"of":5,"stoppedAt":null,"observation":{ ... }}
```

- `step` lines arrive in order, one per Step that ran. Steps after a failure appear in `final.skipped`.
- `progress` lines are advisory. The TS server turns them into MCP `notifications/progress` when the client sent a progress token.
- `final.observation` is built *after* the last Step, on the main thread, from the `see` selector. Even a failed or refused Plan returns it, because reads are always allowed.
- A screenshot travels in the Observation as `{ "jpeg": "<base64>", "w":2560, "h":1440, "affine":[a,b,c,d,e,f], "residualPx":0.4 }`. Node draws the grid.

### 2.4 Error model

Each failed Step carries `error: { code, message, detail, hint? }`. The `code` set is closed. Adding a code is a minor version bump.

| code | Meaning | detail |
|---|---|---|
| `wrong_screen` | The Step needs a screen it is not on and cannot get there by itself | `{ need: ["inMatch"], actual: "mainMenu", busy: false }`; `hint` names the `goto` that would fix it |
| `busy` | Loading or a menu transition did not settle within the Step's budget | `{ actual, waitedMs }` |
| `flaggable_mode` | The Gate refused an **Action** (ADR 0005) | `{ mode: "race", eventId }`; reads in the same Plan still ran |
| `cannot_afford` | **Cash**, **Monkey Money** or Knowledge Points short | `{ price, have, currency }` |
| `invalid_placement` | The game's placement check said no | `{ reason: "water"\|"track"\|"overlap"\|"outOfBounds"\|"limit" }` |
| `locked` | **Tower Type**, **Upgrade**, **Hero**, **Map** or **Mode** not unlocked | `{ what }` |
| `not_allowed` | The game refused for another reason (crosspath, max one **Hero**, ability on cooldown, Paragon requirements) | the game's reason |
| `not_found` | Unknown **Tower Id**, type, ability, panel action, power or label | `{ kind, value }` |
| `quote_required` | A Purchase without `confirm: true` and a quote; this is the normal first half of the protocol, so `ok` is false but the Step also carries `quote` | `{ quote }` |
| `quote_stale` | The quote expired or the shown price changed | `{ quote }` (a fresh one) |
| `save_exists` | `goto match` hit a saved game with `onSave: "refuse"` | `{ map, round }` |
| `timeout` | A `wait` or the Plan deadline ran out; the game is untouched, so this is resumable | `{ round, lives, cash }` |
| `cancelled` | The client disconnected or aborted | — |
| `game_error` | The adapter threw; Core caught it at the Step boundary | the exception type and message, never a stack trace with game internals |

The Node side adds two codes of its own, never sent by the mod: `game_not_running` (connection refused, or no `connection.json`) and `protocol_mismatch` (`409`, or `hello.v` ≠ 1).

### 2.5 Long-running and multi-frame work

The whole Plan is **one coroutine**, started by one main-thread job (ADR 0003). PlanRunner writes it as a C# iterator (`IEnumerator<Yield>`) in Core and hands it to `IFrameHost.Start`. In production that is `MelonCoroutines.Start`. In tests it is `ManualFrames`. Each Step is a sub-iterator: it calls `Do`, then yields `NextFrame` until `Poll` settles or the Step's frame budget runs out. Waits yield frames and read `DrainEvents()`. A `wait` resolves early on `Victory` or `Defeat` whatever it was waiting for, and reports `reached: "victory"` or `"defeat"`. The HTTP thread only awaits a `Channel<Line>` that the coroutine writes to. It never touches the game.

Long waits use one request held open (ADR 0002). Claude Code's `MCP_TOOL_TIMEOUT` is about 28 h by default, but other hosts are stricter, so Compiler clamps each `wait` to `BTD6_MCP_MAX_WAIT_MS` (default 300000). A clamped wait returns `timeout` with the current Round, and calling it again resumes it, because waiting changes nothing.

### 2.6 Concurrency

At most one Plan that contains an **Action** runs at a time. A second one gets `503 busy` straight away, never a queue. Read-only Plans (only `check`/`wait` Steps, or no Steps) may run while an acting Plan is parked in a `wait`. They are separate coroutines, and each Step body still runs to completion within a frame.

### 2.7 Versioning

- `v` in the URL and in the body is the major version. A breaking change goes to `/v2/run`, and the mod serves both for one release.
- `hello.minor` and `hello.caps` let Node detect features. Unknown Step kinds get `bad_plan` with `detail.supported = caps`.
- Unknown fields in a Step are rejected (`bad_plan`), not ignored, so a typo never turns into a silent no-op.
- `hello.game` lets Node warn when the game version differs from the Mod Helper `WorksOnVersion` the mod was built against.

### 2.8 The game on the wrong screen

Every Step declares the screens it needs (`place`: `inMatch`; `buy knowledge`: any menu; `goto match`: any screen). Before each Step, PlanRunner compares that with `IGameAdapter.Screen()`:

1. `busy`: it yields frames for up to 10 s (the Step's settle budget), then fails with `busy`.
2. Wrong screen, and the Step is a **goal step** (`goto`, `buy`): the Navigator routes there, but only through edges that do not abandon a **Match**. A `buy` from inside a Match fails with `wrong_screen` rather than quitting the Match. Only an explicit `goto: { menu: {} }` quits.
3. Wrong screen, and the Step is a plain step (`place`, `tower`, ...): it fails with `wrong_screen`, `detail.actual`, and a `hint` such as `{"goto":{"match":{...}}}` or "dismiss the victory screen with goto freeplay or goto menu".

The Observation in `final` always repeats `screen`, so Claude never has to guess.

---

## 3. MCP tool surface

Three tools. The step vocabulary is the real interface Claude learns, and it is shared by `act` and (partly) `look`.

| Tool | Purpose | Key params | Annotations |
|---|---|---|---|
| `look` | Read anything: board, towers, tower types, hero panel, map areas, profile, current events, a gridded screenshot. Never changes anything. | `see: Selector[]` (default `["screen","match","towers"]`), `towers?: number[]`, `check?: {type, at}[]` (placement probes), `events?: ("races"\|"bosses"\|"ct"\|"odyssey"\|"daily")[]`, `grid?: {step, longEdge}` | `readOnlyHint: true`, `idempotentHint: true`, `openWorldHint: true` (NK Open Data) |
| `act` | Do a sequence of player **Actions** and waits, then see the result. | `steps: Step[]` (every kind in §2.2 except `buy`), `see?: Selector[]`, `continueOnError?`, `deadlineMs?` | `destructiveHint: true`, `readOnlyHint: false` |
| `purchase` | Spend **Monkey Money**, Knowledge Points or tower XP through the game's own buy flow. The first call quotes, the second commits. | `item: PurchaseKey`, `confirm?: boolean`, `quote?: string` | `destructiveHint: true`; `_meta["anthropic/requiresUserInteraction"]: true` when the user turned on "confirm purchases" |

Why three and not one:
- `look` must be `readOnlyHint` so hosts can auto-approve it.
- `purchase` is split from `act` only because annotations are per tool, and per-tool `requiresUserInteraction` must not also gate placing a Dart Monkey.

Nothing else justifies another tool.

**Mapping onto the protocol:**

| Tool call | Plan sent | Response rendering |
|---|---|---|
| `look({see, check})` | `steps: check[]` (read-only), `see` | Text summary of the Observation + `structuredContent`; if `screenshot` is in `see`, an image block drawn by Vision; if `events` is set, OpenData runs in parallel and is merged in |
| `act({steps, see})` | `steps` as given, `see` defaulted to `["match", {towers: touched}]` | One line per Step (`✓ place DartMonkey → tower 7, cash 620`), the first error with its hint, then the Observation |
| `purchase({item})` | `steps: [{goto: implied screen}, {buy: {item}}]`, `see: ["profile"]` | "Monkey Knowledge `MoreCash` costs 1 Knowledge Point (you have 4). Call again with `confirm: true, quote: "q_7f3"`." |
| `purchase({item, confirm: true, quote})` | `steps: [{goto}, {buy: {item, confirm: true, quote}}]` | "Bought. Knowledge Points 4 → 3." or `quote_stale` with the new price |

Tool descriptions are short and give one worked example each. The `act` input schema is a zod discriminated union of Step kinds with `.describe()` on every field. `z.toJSONSchema` writes it to `protocol/plan.schema.json`, which the C# tests also load (§5).

---

## 4. Usage examples

### (a) CHIMPS game, a Dart Monkey to 0-0-2, one Round

Claude needs to see the **Map** before choosing a spot, so it makes two calls.

```jsonc
// 1  act: get into the Match and look at it
{ "steps": [ { "goto": { "match": { "map": "MonkeyMeadow", "difficulty": "Hard",
                                    "mode": "Clicks", "hero": "Quincy", "onSave": "refuse" } } } ],
  "see": ["match", "map", "screenshot"] }
```
Wire: `hello` → `step 0 ok goto {screen:"inMatch"}` (with `progress` lines during the load) → `final` with the board, `map.areas` and a JPEG plus affine. Node returns the gridded image: lines every 25 world units, labelled.

```jsonc
// 2  act: place, upgrade, start, wait
{ "steps": [
    { "check": { "type": "DartMonkey", "at": [-40, 12] } },
    { "place": { "type": "DartMonkey", "at": [-40, 12] }, "as": "d1" },
    { "tower": { "id": "$d1", "tiers": "0-0-2" } },
    { "round": { "start": true } },
    { "wait":  { "for": "roundEnd", "timeoutMs": 120000 } } ],
  "see": ["match", { "towers": ["$d1"] }] }
```
The coroutine runs:
- `check` reads `Placement`.
- `place` calls `Place`, polls until `TowerPlaced(7)`, binds `d1 = 7`.
- `tower` gets `[Upgrade(7, bottom), Upgrade(7, bottom)]` from TierPlanner. Before each upgrade it reads the price and checks Cash. If Cash runs short at the second upgrade, the Step fails with `cannot_afford {price:  ..., have: ...}` and `round`/`wait` are skipped.
- `round` calls `StartRound`.
- `wait` yields frames until `RoundEnded`.

Rendered result:
```
✓ check DartMonkey at (-40,12): placeable (land)
✓ place DartMonkey → tower 7 (−200 cash)
✓ tower 7 → 0-0-2 (2 upgrades)
✓ round 1 started
✓ round 1 ended  ·  round 2 · lives 100 · cash 791
```

### (b) Buy a Monkey Knowledge item

```jsonc
// 1
purchase({ "item": { "knowledge": "MoreCash" } })
```
Plan: `goto {knowledge}` (the Navigator routes from the main menu; from inside a Match it returns `wrong_screen` with the hint `goto {menu}`, because leaving a Match is Claude's call), then `buy` without confirm. The adapter opens the item with the game's own `BtnClicked` selection and reads the price the panel shows. QuoteBook issues `q_7f3`. The Step returns `ok: false, code: quote_required, quote: {id:"q_7f3", price:1, currency:"knowledgePoints", have:4, expiresInS:120}`. Render: "costs 1 Knowledge Point (you have 4); call again with confirm".

Claude relays the price to the user, then calls:

```jsonc
// 2
purchase({ "item": { "knowledge": "MoreCash" }, "confirm": true, "quote": "q_7f3" })
```
`buy` re-reads the price. If it still matches the quote, it calls `PressBuy` (the selected panel's own button `onClick.Invoke()`), waits for `acquiredKnowledge` to contain the id, and returns `{bought:true, balance:{knowledgePoints:3}}`. If the price differs or the quote expired, it returns `quote_stale` with a fresh quote and does not buy. `confirm: true` without a quote counts as a first call: it is never a blind buy.

### (c) An Action attempted in a race

```jsonc
act({ "steps": [ { "place": { "type": "NinjaMonkey", "at": [10, -30] } } ], "see": ["match"] })
```
- Before the Step runs, the Gate sees `ModeFacts{canGetFlagged:true, kind:"race", eventId:"..."}`.
- The Step fails with `flaggable_mode`. Nothing reaches `IGameAdapter.Do`.
- `final.observation.match` is still filled in, because reads are allowed.

Render: "Refused: this Match is a race, a Flaggable Mode. Ninja Kiwi flags accounts that use a modded client here, so btd6-mcp only reads. Board: round 14, lives 87, cash 2,310."

`look` in the same race works as usual, screenshot included.

---

## 5. Test strategy at each seam

**The contract is a set of golden transcripts.** The directory `protocol/` at the repo root holds `plan.schema.json` (generated from zod), plus `cases/*.json`. Each case is three things:
- a FakeGame scenario: the screen, Cash, Towers, prices, flaggable or not, and scripted refusals;
- a Plan;
- the expected NDJSON lines, with timing fields masked.

Both languages test against the same files.

| Seam | Adapter in test | What is tested | Tool |
|---|---|---|---|
| PlanRunner ↔ IGameAdapter, IFrameHost | `FakeGame`, `ManualFrames` | Every golden case; the Gate (every Action kind × flaggable on/off; a read-only Plan in a race); wrong-screen and busy handling; labels; TierPlanner orders and crosspath refusals; wait resolution on round end, victory, defeat and timeout; the quote protocol (no confirm, confirm without quote, stale price, expiry, a second redeem); stop-on-error and `continueOnError`; the deadline; cancellation at the next yield; the per-frame budget; a FakeGame that throws → `game_error` and the next Plan still runs | xUnit |
| Internal seams (Navigator, TierPlanner, QuoteBook, AffineFit, ErrorMap) | none (in-process) | Routes from every screen to every Destination, plus the "never abandon a Match implicitly" property; AffineFit recovering a known affine from noisy samples, with a residual | xUnit, kept only where a golden case would be clumsy; delete them if they duplicate golden cases (replace, don't layer) |
| BridgeHost ↔ socket | real loopback HttpListener on a random port, a stub `IPlanRunner` | 401 / 400 / 409 / 503; NDJSON flushing order; a client disconnect cancels the token; the TcpListener fallback runs the same suite | xUnit |
| Plan schema shared between TS and C# | — | C#: every `cases/*.json` Plan deserializes and round-trips; `plan.schema.json` rejects what C# rejects (one shared invalid set). TS: the zod schema regenerates byte-identical `plan.schema.json` (CI fails on drift) | xUnit + Vitest |
| ToolSurface ↔ Bridge | `FakeBridge` replaying the golden transcripts | Each tool's argument → Plan (Compiler snapshots); rendering of every error code with its hint; progress notifications; `purchase` two-call flow; `requiresUserInteraction` only when the setting is on | Vitest + `@modelcontextprotocol/client` over an in-memory transport |
| HttpBridge ↔ mod | `Btd6Mcp.FakeHost` (real Core and BridgeHost over FakeGame) started by the CI job | Discovering `connection.json` from a temp game dir; token; streaming; `game_not_running` when the host is down; `protocol_mismatch`; the full golden suite end to end, so both sides run real code | Vitest (CI job with the .NET SDK) |
| OpenData ↔ Ninja Kiwi | `FixtureOpenData`; for `NkOpenData`, a local `http` server serving fixtures | Cache TTL, partial failure, schema drift is tolerated (permissive zod) | Vitest |
| Vision | none (real sharp) | A known affine → grid lines at the expected pixels (probe pixels); long-edge resize; a large residual → warning in the legend | Vitest |
| Il2CppGame ↔ BTD6 | the real game | **Conformance run**: the subset of golden cases tagged `live` (place, upgrade, sell, round, wait, goto menu, look) run by `npm run conformance -- --live` through HttpBridge against a running game in a throwaway profile. The assertions are the same ones FakeGame passes. This is the only test of the shallow adapter, and it is manual by necessity | Vitest, manual, before each release and after every game update |

The live conformance run is what makes FakeGame trustworthy: the same cases pass against both adapters. When the real game disagrees, the case is fixed first, then FakeGame.

---

## 6. Trade-offs

**Where leverage is high**

- **The single endpoint and the Plan.** A new capability (say, a new **Hero Panel** or a new **Power**) is a new Step kind or a new `PanelAction` id: one zod variant, one Core expansion, maybe one Primitive. There is no new route, no new tool and no new auth or error path. Transport, auth, versioning, cancellation, the Gate and the error model are written once and cover every feature.
- **PlanRunner's depth.** One `Run(plan)` exposes batching, labels, waits, navigation, tier planning, quoting, gating and error mapping. All of it is exercised in xUnit through one interface with FakeGame, and none of it needs the game.
- **Goal steps.** `goto match` replaces about six menu calls, and the guards (settled main menu, saved-game check, the 58.0 quit workaround) sit in one place, the Navigator, instead of in Claude's prompt history. `tiers: "0-0-2"` replaces per-click upgrade calls and checks prices between clicks.
- **The always-present Observation.** Wrong-screen recovery, post-Action state and refusals all come back in the same shape, so Claude rarely needs a follow-up `look`.
- **Golden transcripts.** One set of files tests C# Core, TS rendering, the HTTP stack end to end (FakeHost) and the live game. That is four uses of one artifact.

**Where leverage is thin, or the cost is real**

- **The complexity moved into the grammar.** "Three tools" is true, but the `act` schema is a union of eleven Step kinds with nested selectors. That is a long tool description, and a model can still pick a wrong field. The vocabulary must be as carefully named as a tool list would be. The mitigations are strict `bad_plan` errors that name the offending path, and one example per kind in the description.
- **Partial failure is not atomic.** A Plan that fails at Step 3 has already spent Cash on Steps 1–2. That is honest (the game has no rollback), but Claude must read `completed`/`skipped`. A per-tool design makes the unit of failure obvious.
- **Coarse annotations.** `act` is `destructiveHint` for everything, including toggling fast forward. A host that prompts on destructive tools prompts for every `act`. Only Purchases get a separate tool.
- **The shallow adapter is still wide.** About 18 Primitives plus readers live in `Il2CppGame`, and that is where game updates break things. This design does not make that code smaller. It makes it *dumb*, so breakage is local and found by the live conformance run, but it remains the riskiest code and has no CI coverage.
- **One coroutine per Plan.** A long Plan holds the acting slot (`503` for anyone else) for its whole duration, waits included. That is acceptable for one agent, and wrong if several agents ever share one game.
- **Streaming responses.** NDJSON over chunked HTTP is more machinery than request/response JSON (framing, flush, disconnect detection, the TcpListener fallback must also do chunking). It earns its keep only through progress notifications and early step feedback during long waits.
- **Debuggability.** Every log line is "POST /v1/run". Logs must carry `plan.id` and the Step index, or a failure is hard to find.
- **TierPlanner duplicates a game rule** (crosspath legality) as a pre-check. The game's `CanUpgradeTower` stays final, so a wrong pre-check only gives a worse message, never a cheat. It is still logic to keep in step with the game.
