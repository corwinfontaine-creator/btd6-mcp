# Design alternative 3: built for the common caller

Status: proposal, 2026-12-19. One of several competing designs. Vocabulary: GLOSSARY.md for the domain, `codebase-design` (SKILL.md, DEEPENING.md) for architecture. Settled decisions: ADR 0001-0008.

## 0. The constraint and what it changes

The most common caller is **Claude playing a Match turn by turn**: look, place or upgrade a few **Towers**, play a **Round**, read what happened, repeat, hundreds of times per **Match**. Everything else (menus, **Profile**, **Purchases**, screenshots) is rare by comparison.

The obvious design is a small set of generic tools (`get_state`, `act {kind, ...}`, `wait {event}`) over a generic RPC, with Claude composing them. This design does the opposite on four axes:

| Obvious design | This design |
|---|---|
| Few generic tools; Claude composes | ~38 intent-named tools; one obvious tool per thing a player does |
| Actions return "ok"; Claude calls `get_state` after | **Every** call returns a **Turn Report**: the outcome plus what changed on the board since Claude last looked |
| Start a **Round**, then wait for it, as two calls | `play_round` is one call: start, wait, report. The turn boundary is a tool |
| Upgrade one **Tier** at a time | `upgrade_tower(tower, to: "0-0-2")`: name the target **Tiers**; the mod walks the path |
| Errors say what went wrong | Errors say what went wrong **and which tool to call next** (wrong screen, bad placement with nearby valid **World Positions**, unknown name with suggestions) |
| Claude must navigate menus screen by screen | `start_match(map, difficulty, mode, hero?)` from any menu screen; the mod plans the route |

Price paid: a wider tool list (tokens in every context), a wider port between the mod's core and the game, and per-hero tools that age with game updates. Section 6 weighs this.

Two terms this design proposes adding to GLOSSARY.md (marked *new* below):

- **Turn Report** *(new)*: what a tool returns after any call made during a **Match**: the outcome, the **Cash**, **Lives** and **Round**, and every change to the player's **Towers** since the previous report.
- **Screen** *(new)*: the game view the player is on (main menu, hero select, Monkey Knowledge, in a **Match**, victory, defeat, loading). Every response names it.

## 1. Module map

### 1.1 The mod (C#, GPL-3.0, ADR 0007)

Three projects. The seam that matters is `IGame`: everything above it builds and runs under xUnit with no game assemblies.

```
Btd6Mcp.Core        net6.0, BCL only, no Il2Cpp/Unity/MelonLoader/Mod Helper references
Btd6Mcp.Game        net6.0, references Il2Cpp proxies + Mod Helper 3.6.15; the only code touching InGame.instance
Btd6Mcp.Core.Tests  xUnit; FakeGame, ManualFrames, FakeClock
```

#### Core modules

**`Endpoint`** (the mod's external interface: the HTTP bridge)
- Interface: `Endpoint.Start(EndpointOptions{port, connectionFilePath}, OpTable, IClock)`, `Stop()`. Speaks the protocol of section 2.
- Hides: `HttpListener` on `127.0.0.1:7643`, the `localhost` and `TcpListener` fallbacks (research 3.3), token generation and the `connection.json` write (research 3.6), constant-time token comparison, JSON (`System.Text.Json`), the version header, the HTTP thread itself.
- Dependencies: `HttpListener`, file system — **local-substitutable** (tests bind an ephemeral loopback port and a temp directory). No port needed.
- Invariant: never touches an IL2CPP object (ADR 0003); it only builds a `Call` and hands it to `Dispatcher`.

**`Dispatcher`** (deep: the heart of the core)
- Interface: `Task<Envelope> Handle(Call call)` where `Call = {op, args: JsonElement, deadline}`.
- Hides, in order: op lookup in `OpTable`; argument binding to the op's DTO; enqueueing a job on `MainThreadQueue`; *inside the job, on the main thread*: reading `Screen` and `ModeFacts`, the screen requirement check, the **Action** gate (`ActionGate`), running the op, attaching the post-call `BoardSnapshot` to any in-**Match** response; deadline handling and the conversion of a still-running op into a `pending` wait; exception-to-error-code mapping (`ErrorMap`).
- Dependencies: `MainThreadQueue`, `OpTable`, `IGame` (injected), `IClock`.
- Leverage: every op gets screen checks, gating, the board attachment, timeouts and error mapping by being registered; no op repeats them.

**`OpTable`**
- Interface: a static list of `OpSpec{name, kind: Read|Action|Purchase, screens: ScreenSet, defaultDeadline, run}`; `run` is either `Func<IGame, TArgs, TResult>` (one frame) or `Func<IGame, TArgs, FrameScript<TResult>>` (multi-frame).
- Hides: nothing much; it is the catalogue. Its value is locality: the one file that says which ops are **Actions**, which **Screens** they need, and how long they may take.

**`MainThreadQueue`**
- Interface: `Task<T> Submit<T>(Func<T> work, DateTime deadline)` (any thread); `Drain(TimeSpan budget)` (main thread, called from `OnUpdate`).
- Hides: `ConcurrentQueue<Job>`, `TaskCompletionSource` with `RunContinuationsAsynchronously`, the atomic job state (queued, running, done, abandoned), the per-frame budget, dropping jobs whose caller has gone.
- Dependencies: `IClock` (**in-process**; adapters `SystemClock`, `FakeClock`).

**`FrameScript`** (multi-frame ops written once, in the core)
- Interface: a C# iterator `IEnumerable<FrameWait>` with `FrameWait` = `NextFrame | EndOfFrame | Until(Func<bool>, maxFrames) | Seconds(s)`, ending in a result. Ops such as `place_tower` (submit, then `Until(callback fired)`), `use_power` (prime, then commit at the position, then `Until(item consumed)`), menu navigation and screenshots are written as `FrameScript`s.
- Run by `IFrameRunner.Start(script, onDone)`. This is the port that keeps ADR 0003 intact: the job starts the script on the main thread, and the production adapter runs it as a MelonLoader coroutine.
- Adapters: `MelonFrameRunner` (Game project: translates `FrameWait` to `yield return null` / `WaitForEndOfFrame` inside `MelonCoroutines.Start`) and `ManualFrames` (tests: `Tick()` advances one frame). Two adapters: real seam.
- Leverage: sequencing logic (timeouts per step, "the callback never came", "the power was not consumed") is tested in xUnit even though every step calls the game.

**`ActionGate`**
- Interface: `GateDecision Decide(OpKind kind, ModeFacts facts)` → `Allow` or `Refuse{code: "flaggable_mode", mode}`.
- Hides: the ADR 0005 rule. Reads always pass. **Actions** and **Purchases** are refused when `facts.canGetFlagged` is true (Mod Helper's `CanGetFlagged()`: races, public co-op, Odyssey). Nothing else is refused; research 3.8's wider list is superseded by ADR 0005.
- Dependencies: none (**in-process**). Pure function.

**`PurchaseDesk`** (the Purchase confirmation protocol)
- Interface: `Quote Quote(PurchaseKey key, Price shown, Balance balance)`; `ConfirmResult Confirm(PurchaseKey key, Price shownNow)` → `Proceed` | `NoQuote` | `QuoteExpired` | `PriceChanged{old,new}`.
- Hides: quotes keyed by `(purchase kind, item id)`, single use, 120 s expiry, cleared on any **Screen** change that leaves the shop. A **Purchase** op with `confirm` absent or false always returns a quote and changes nothing; with `confirm: true` it proceeds only if a matching live quote exists and the price the game shows now equals the quoted price.
- Dependencies: `IClock` (**in-process**).

**`UpgradePlanner`**
- Interface: `UpgradePlan Plan(Tiers current, Tiers target)` → ordered list of `(path)` steps, or `Invalid{reason}` (target below current: "use sell_tower", not a downgrade).
- Hides: step ordering (one path to its target before the next, lowest path first, so that a partial plan leaves the most useful **Tower**). It does *not* encode crosspath rules or prices (ADR 0006): each step asks the game (`IGame.UpgradeQuote`) and the op stops at the first step the game refuses, reporting how far it got and why.
- Dependencies: none (**in-process**).

**`PlacementAdvisor`**
- Interface: `IReadOnlyList<WorldPosition> Nearest(WorldPosition wanted, Func<WorldPosition, bool> canPlace, int count = 3)`.
- Hides: a spiral sample at 4-unit steps out to 40 units, clipped to the board (about x ±150, y ±116, research 3.5), with a cap of 200 probes per call so one frame stays inside budget. `canPlace` is `IGame.CheckPlacement` bound to a **Tower Type**.
- Dependencies: none (**in-process**; the predicate is injected).

**`NameResolver`**
- Interface: `Resolution Resolve(string input, IReadOnlyList<NamedThing> live)` → `Exact(id)` | `Unique(id)` | `Ambiguous(candidates)` | `Unknown(suggestions)`.
- Hides: case, spaces and punctuation folding ("dart monkey", "DartMonkey", "Dart"), display-name versus id matching, edit-distance suggestions. Runs against names read live from the game (**Tower Types**, **Heroes**, **Maps**, **Powers**, Monkey Knowledge, Geraldo items, Corvus spells), never a shipped table.
- Dependencies: none (**in-process**).

**`ScreenRoutes`**
- Interface: `Route Plan(Screen from, Screen to)` → list of `MenuStep` (for example `Back`, `Open(MenuName)`), or `Unreachable{reason}`.
- Hides: the small graph of menu **Screens** reachable without an **Action** on the **Match** (main menu, map select, hero select, Monkey Knowledge, upgrades, powers shop). Leaving a **Match** is never planned implicitly: from `in_match` the route is `Unreachable{hint: quit_to_menu}`.
- Dependencies: none (**in-process**). Executed by a `FrameScript` that calls `IGame.Menu(step)` and waits `Until(screen == next && !transitioning)`.

**`EventLog` and `Waits`**
- Interface: `EventLog.Append(MatchEvent)` (main thread, from Mod Helper hooks); `long Seq`; `Waits.Register(WaitSpec{until: RoundEnd|MatchEnd, sinceSeq}, deadline)` → `waitId`; `Waits.Poll(waitId, maxBlock)` → `Done(events, outcome)` | `Pending(progress)` | `Cancelled(reason)`.
- Hides: a sequence-numbered ring buffer of `RoundStarted(n)`, `RoundEnded(n)`, `Leaked(layers)`, `Victory`, `Defeat`, `HeroLevelled(level)`, `MatchStarted`, `MatchRestarted`, `MatchQuit`; waiters that cannot miss an event because they match on `seq > sinceSeq`, not on "is the round active now" (auto-start starts the next **Round** at once, research 02 §6); the fallback poll of `AreRoundsActive()`/health from `OnUpdate`.
- Dependencies: `IClock` (**in-process**).

**`AffineFit`**
- Interface: `Fit Solve(IReadOnlyList<(WorldPosition world, PixelPoint px)> samples)` → `{a,b,c,d,e,f, residualPx}`.
- Hides: least squares over the sampled `GetWorldFromPointer` pairs (ADR 0008), rejection of degenerate samples, the residual.
- Dependencies: none (**in-process**).

**`ErrorMap`** and **`Contract`**
- `Contract`: the DTOs that cross the protocol and the port (`BoardSnapshot`, `TowerView`, `TowerTypeView`, `ModeFacts`, `ScreenView`, `ProfileView`, `Quote`, `Envelope`, `ErrorBody`). Plain records, no behaviour.
- `ErrorMap`: `ErrorBody From(Exception | GameRefusal)`. Every error code of section 2.4 is produced here and nowhere else.

#### The port: `IGame` (Core → Game)

What crosses: only `Contract` DTOs, ids (`int` **Tower Id**, `string` type/item ids), enums and primitives. No IL2CPP type, no Unity type, no references kept between calls (ADR 0003: the adapter looks objects up by id on every call).

```
// reads (one frame)
ScreenView      Screen();                      // id, detail, transitioning
ModeFacts       Mode();                        // map, difficulty, mode, canGetFlagged, isAccountFlagged
BoardSnapshot   Board();                       // cash, lives, round, phase, speed, autoStart, towers[], hero, powers owned
TowerDetail     Tower(int towerId);            // per-path next price/allowed, targeting options, abilities, panel
IReadOnlyList<TowerTypeView> TowerTypes();     // incl. locked, flagged; base cost at current difficulty
ProfileView     Profile();
PlacementCheck  CheckPlacement(string type, WorldPosition at);  // ok | reason, cost
UpgradeQuote    UpgradeQuote(int towerId, int path);            // allowed | reason, price
IReadOnlyList<NamedThing> Names(NameKind kind);
// inputs: each starts a player-path input and returns a ticket the script polls
InputTicket     Place(string type, WorldPosition at);
InputTicket     Upgrade(int towerId, int path);
InputTicket     UpgradeParagon(int towerId);
SellResult      Sell(int towerId);
void            SetTargeting(int towerId, string targeting);
void            SetTargetPoint(int towerId, WorldPosition at);
InputTicket     UseAbility(int towerId, string ability, WorldPosition? at);
InputTicket     PrimeAndCommit(PrimeKind kind, string itemId, WorldPosition? at, int? onTower); // power, insta, geraldo item
void            CorvusCast(string spell); void CorvusStop(string spell);
void            PressPanelButton(int towerId, string buttonId);
void            StartRound(); void SetFastForward(bool on); void SetAutoStart(bool on);
TicketState     Poll(InputTicket t);           // pending | accepted(newTowerId?) | rejected(reason)
// menus and purchase UI
void            Menu(MenuStep step);
void            BeginMatch(MatchSpec spec);   // InGameData + LoadGame from a settled main menu
void            ContinueSaved(string map); void Restart(); void Quit(); void Freeplay();
void            ChooseHero(string hero);
Price           ShownPrice(PurchaseKey key);   // read from the game's own buy UI
void            PressBuy(PurchaseKey key);     // the game's own buy button + popup OK
// capture
CaptureFrame    CaptureAtEndOfFrame();         // jpeg bytes + sampled (world, px) pairs
```

Adapters: `Il2CppGame` (production, Game project) and `FakeGame` (tests: an in-memory board with scripted acceptances, refusals, prices and **Screens**). Two adapters: real seam. Dependency category: **true external (mock)**, since the game is Ninja Kiwi's and cannot load in a test.

#### Game project modules (thin by design)

- **`ModEntry`** (`BloonsTD6Mod`): `OnApplicationStart` builds the core, starts `Endpoint`; `OnUpdate` calls `MainThreadQueue.Drain(4 ms)`; Mod Helper hooks (`OnRoundStart`, `OnRoundEnd`, `OnVictory`, `OnDefeat`, `OnMatchStart`, `OnRestart`, `OnMatchEnd`, `PostBloonLeaked`, `OnTowerPlaced/Upgraded/Sold`) append to `EventLog`.
- **`Il2CppGame : IGame`**: each method is a few lines over `InGame.instance.bridge`, `InputManager`, `MenuManager`, `Game.instance.GetPlayerProfile()`, following research 3.4 (checks on, no cost override, prime-then-commit for **Powers**, **Insta Monkeys** and Geraldo items, buy buttons for **Purchases**; ADR 0004). Banned calls (research §5) appear nowhere; a CI grep test enforces the list.
- **`MelonFrameRunner : IFrameRunner`**.
- **`UiProbe`** (debug only): walks active `Button`s for `ui_inspect` and invokes one for `ui_click`, to pin the UNCONFIRMED buttons (research Q18-21).

### 1.2 The MCP server (TypeScript, MIT)

```
src/
  bridge/     BridgeClient port; HttpBridge; FakeBridge (+ FakeMatch)
  catalog/    ToolCatalog: every tool's name, description, zod schema, op, annotations
  runner/     ToolRunner: the one generic handler
  narrator/   Narrator: Turn Reports and Round Reports
  hints/      NextStep: error code / needed Screen -> tool name and sentence
  waits/      LongWait: re-polls pending waits, sends progress
  overlay/    GridOverlay (pure projection + SVG) and Compose (sharp)
  opendata/   EventsClient (Ninja Kiwi Open Data API)
  server.ts   createServer(deps); index.ts: serveStdio
```

**`BridgeClient`** (port; **remote but owned**)
- Interface: `call(op: string, args: object, opts?: {signal, maxBlockMs}): Promise<Envelope>`; `hello(): Promise<Hello>`.
- `HttpBridge` hides: reading `<BTD6_GAME_DIR>/UserData/btd6-mcp/connection.json` on every connect attempt, `BTD6_MCP_TOKEN`/`BTD6_MCP_PORT` overrides, the `hello` version check, reconnection after a game restart, mapping `ECONNREFUSED` and 401 to envelope errors (`mod_not_running`, `token_mismatch`), and retrying `busy` up to 5 s with the mod's `retryAfterMs`.
- `FakeBridge` hides: `FakeMatch`, a toy in-memory **Match** (cash, lives, rounds, towers with tiers, a placement grid, one Flaggable switch, a purchase shelf) that answers every op in the protocol with envelopes shaped like the mod's.
- Two adapters: real seam.

**`ToolCatalog`**
- Interface: `tools: ToolDef[]`, each `{name, title, description, input: ZodObject, op, kind: read|action|purchase|wait, annotations, render?}`.
- Hides: all wording Claude sees. Descriptions follow one template: first line "Use when …", then the **Screen** it needs, then what it returns. Locality: every model-facing string lives here.

**`ToolRunner`** (deep: the TS twin of `Dispatcher`)
- Interface: `register(server, catalog, deps)`. One generic handler serves all ~38 tools.
- Hides: zod validation; `bridge.call`; `pending` → `LongWait`; success → `Narrator`; error → `NextStep` text plus `isError: true` and the code in `structuredContent`; the "confirm purchases" `_meta["anthropic/requiresUserInteraction"]` toggle (research 3.7); stderr-only logging.
- Dependencies: `BridgeClient` (injected), `Narrator`, `NextStep`, `LongWait`.

**`Narrator`** (deep; the main leverage for the common caller)
- Interface: `report(toolName, envelope): {text, structuredContent}`; `roundReport(waitResult): {text, structuredContent}`.
- Hides: the last `BoardSnapshot` seen per **Match** id; the diff (towers added, sold, upgraded, **Hero Level** changes, **Abilities** now ready, cash/lives/round deltas), including changes Claude did not cause; a compact text form (one line per changed **Tower**, the unchanged ones summarised as a count); "affordable now" (each **Tower**'s next-tier prices at or under current **Cash**, from the snapshot, no game data); the full snapshot only in `structuredContent`.
- Dependencies: none (**in-process**).

**`NextStep`**
- Interface: `hint(error: ErrorBody, screen: ScreenView): string`.
- Hides: the map from error codes and needed **Screens** to the tool Claude should call next ("You are on the main menu. Call start_match or continue_saved_match first."). The mod reports facts (screen, needed screens); only TS knows tool names.
- Dependencies: `ToolCatalog` (**in-process**).

**`LongWait`**
- Interface: `run(waitId, {totalMs, onProgress}): Promise<Envelope>`.
- Hides: re-polling `wait` with `maxBlockMs: 20000` until `done`, `cancelled` or the total cap (default 600 s); MCP progress notifications per poll ("round 7 of 100, 2 lives lost"); cancelling on the MCP request's abort signal.
- Dependencies: `BridgeClient`, a clock (**in-process**, fake timers in Vitest).

**`GridOverlay`**: `project(fit, step, outSize) → lines+labels` and `svg(lines)` (pure), `compose(jpeg, svg, longEdge=1568)` (sharp, **local-substitutable**: runs in CI).

**`EventsClient`**: `current(): Promise<EventsView>` over `data.ninjakiwi.com/btd6/{races,bosses,ct,odyssey,challenges/filter/daily}`, with a 10-minute cache. Dependency `fetch` injected: **true external (mock)**; adapters global `fetch` and a fixture fetch.

## 2. Bridge protocol (v1)

### 2.1 Transport

- `GET /v1/hello` (token required) → `{protocol: 1, mod: "0.1.0", game: "58.2", modHelper: "3.6.15", ops: ["look", "place_tower", ...]}`.
- `POST /v1/op/{op}` with a JSON body of arguments. Headers: `Authorization: Bearer <token>`, `X-Btd6-Protocol: 1`.
- HTTP status: `401` bad token, `404` unknown op, `426` protocol major mismatch, `200` for everything else including game-level failures (they are envelopes). Keeping game outcomes in the body means one parser.
- Op names equal MCP tool names wherever a tool maps to one op (most do), so the map from tool to protocol is the identity.

### 2.2 Envelope

```jsonc
// success, in a Match
{ "ok": true,
  "result": { ... op-specific ... },
  "screen": { "id": "in_match", "phase": "between_rounds", "transitioning": false },
  "match":  { "id": "m-7f3a", "map": "MonkeyMeadow", "difficulty": "Hard", "mode": "CHIMPS", "actionsAllowed": true },
  "board":  { "cash": 650, "lives": 1, "round": 6, "lastRound": 100, "speed": "normal", "autoStart": false,
              "towers": [ { "id": 1, "type": "DartMonkey", "tiers": "0-0-2", "at": {"x":-40,"y":20},
                            "targeting": "First", "next": [140, 115, 330], "sell": 250, "abilitiesReady": [] } ],
              "hero": null },
  "seq": 1042 }

// failure
{ "ok": false,
  "error": { "code": "placement_invalid", "message": "On the Track.", "retryable": false,
             "details": { "nearest": [ {"x":-40,"y":28}, {"x":-36,"y":24} ] } },
  "screen": { "id": "in_match", "phase": "between_rounds" },
  "seq": 1042 }

// still running: any op may answer this when it outlives maxBlockMs
{ "ok": true, "pending": { "waitId": "w-19", "progress": { "round": 7, "livesLost": 0 } },
  "screen": { "id": "in_match", "phase": "round_active" }, "seq": 1051 }
```

`board` is attached to every response while `screen.id` is `in_match`, `victory` or `defeat`. It costs about 2 KB on loopback and saves Claude a read per turn; `Narrator` turns it into a short diff.

### 2.3 Long waits and multi-frame actions

One mechanism for both. Every op has a default deadline (one-frame reads 2 s; `place_tower` 5 s; `start_match` 60 s; waits unbounded). A request also carries `maxBlockMs` (default 20000, the most one HTTP request blocks).

1. The job runs; a multi-frame op starts its `FrameScript` and the request awaits its result.
2. If the script finishes within `maxBlockMs`, the response is the result.
3. Otherwise the mod registers the running script under a `waitId` and returns `pending`. The script keeps running on the main thread.
4. TS calls `POST /v1/op/wait {"waitId": "w-19", "maxBlockMs": 20000}` until `ok` or an error.
5. `wait_for_round_end` and `wait_for_match_end` are ops that register a `Waits` entry with `sinceSeq` and go straight to `pending`. `play_round` = `start_round` then a round-end wait with `sinceSeq` taken *before* the start, so a fast **Round** cannot finish unseen.
6. A wait ends `cancelled` with reason `match_restarted`, `match_quit` or `mod_reloaded`; an unknown `waitId` is `wait_unknown` (for example after a game restart).

### 2.4 Error codes

| Code | When | `details` | Retryable |
|---|---|---|---|
| `bad_args` | Arguments do not bind | `field` | no |
| `unknown_name` | `NameResolver` found nothing or several | `kind`, `suggestions[]` | no |
| `wrong_screen` | Op not valid on this **Screen** | `current`, `needed[]` | no |
| `busy` | Loading, menu transitioning, `InGame.instance` null | `retryAfterMs` | yes (TS retries 5 s) |
| `action_refused` | `ActionGate` refused | `reason: "flaggable_mode"`, `mode` | no |
| `cannot_afford` | Game says not enough **Cash**/currency | `price`, `have` | no |
| `placement_invalid` | `CheckPlacement` false or callback false | `reason`, `nearest[]` | no |
| `not_unlocked` | **Tower Type**, upgrade, **Hero**, **Power** locked | `what` | no |
| `upgrade_blocked` | Game refuses a step | `path`, `reason`, `reachedTiers` | no |
| `not_ready` | **Ability**, spell or panel item not available | `cooldownSec?` | no |
| `none_owned` | **Power** or **Insta Monkey** count is 0 | `what` | no |
| `quote_required` / `quote_expired` | `confirm: true` without a live quote | — | no |
| `price_changed` | Shown price differs from quote | `old`, `new` | no |
| `save_exists` | `start_match` on a **Map** with a saved **Match** | `map`, `round` | no |
| `game_rejected` | Input ticket rejected for an unlisted reason | `raw` | no |
| `timeout` | A `FrameScript` step exceeded its frame budget | `step` | no |
| `wait_unknown` / `cancelled` | See 2.3 | `reason` | no |
| `internal` | Anything else (logged with MelonLogger) | `trace` id | no |

TS adds `mod_not_running`, `token_mismatch`, `version_mismatch` (HTTP 426 or `hello.protocol` ≠ 1), `not_supported_by_mod` (op missing from `hello.ops`).

### 2.5 Wrong screen

Each `OpSpec` declares the **Screens** it accepts. The check runs inside the job on the main thread, so it reflects the frame the op would have run in. The response always carries `screen`, and `wrong_screen` carries `needed`. TS turns that into a next tool: `needed: ["in_match"]` from `main_menu` becomes "Not in a Match. Call start_match or continue_saved_match." Menu-only ops (Purchases, `choose_hero`, `start_match`) do not fail from another menu **Screen**: `ScreenRoutes` walks there first. They do fail from `in_match`, with the hint `quit_to_menu`, because leaving a **Match** is an **Action** Claude must choose.

### 2.6 Versioning

`/v1/` is the protocol major. Within v1, changes are additive only: new ops, new optional args, new result fields. TS parses envelopes with loose zod objects (unknown fields pass), and hides tools whose op is absent from `hello.ops`. A breaking change ships as `/v2/` beside `/v1/` for one mod release. The game version in `hello` is reported to Claude by `look` so Claude can tell the user "the mod targets 58.2, the game is 59.0".

## 3. MCP tool surface

Annotations follow research 05 §2.5: reads `readOnlyHint`; sells, restarts, quits and **Purchases** `destructiveHint`; **Purchases** get `requiresUserInteraction` when the user's "confirm purchases" setting is on. Every tool's text output is a **Turn Report** when in a **Match**.

### 3.1 Looking (any Screen)

| Tool | Purpose | Key params |
|---|---|---|
| `look` | Where am I and what is on the board: **Screen**, **Mode**, whether **Actions** are allowed, full board | — |
| `look_tower` | One **Tower** in detail: next price per **Upgrade Path**, allowed or why not, **Targeting** options, **Abilities**, **Hero Panel** buttons | `tower` |
| `list_tower_types` | Every **Tower Type** and **Hero**, locked ones flagged, base cost at this **Difficulty** | `include_locked=true` |
| `check_placement` | Can this **Tower Type** stand here, at what cost; nearest valid spots if not | `tower_type`, `at` |
| `screenshot` | The game view with a **World Position** grid | `grid_step=20`, `region?` |
| `get_profile` | **Monkey Money**, Knowledge Points, owned **Monkey Knowledge**, XP, **Unlocks**, owned **Powers** and **Insta Monkeys** | `section?` |
| `get_events` | Current races, bosses, CT, Odyssey, daily challenges (Node, Open Data API; no mod call) | — |

### 3.2 Playing a turn (in a Match)

| Tool | Purpose | Key params |
|---|---|---|
| `place_tower` | Place a **Tower** by type at a **World Position** | `tower_type`, `at` |
| `place_hero` | Place the selected **Hero** (no type needed) | `at` |
| `upgrade_tower` | Upgrade to target **Tiers**, buying each step; stops and reports at the first refusal | `tower`, `to` ("0-0-2") |
| `upgrade_to_paragon` | Make a **Paragon** from this **Tower** | `tower` |
| `sell_tower` | Sell; reports the refund | `tower` |
| `set_targeting` | Change **Targeting** | `tower`, `targeting` |
| `set_target_point` | Point-targeted towers (Mortar, Dartling, Striker Jones…) | `tower`, `at` |
| `use_ability` | Activate an **Ability**, with a position if it needs one (e.g. DanDMonke Redeploy) | `tower`, `ability?`, `at?` |
| `use_power` | Use an owned **Power** via the game's prime-then-commit mode | `power`, `at?`, `on_tower?` |
| `place_insta_monkey` | Place an owned **Insta Monkey** | `tower_type`, `tiers`, `at` |
| `geraldo_buy_item` | Buy-and-place from Geraldo's shop (**Hero Panel**) | `item`, `at?`, `on_tower?` |
| `corvus_cast_spell` / `corvus_stop_spell` | Corvus's spellbook (**Hero Panel**) | `spell` |
| `press_hero_panel_button` | Any other **Hero Panel** button `look_tower` lists (Rosalia, Quincy stances…) | `tower`, `button` |

### 3.3 Rounds

| Tool | Purpose | Key params |
|---|---|---|
| `play_round` | **The default turn boundary**: start the next **Round**, wait for it to end, return a Round Report (round, lives lost, cash earned, **Hero Level**, **Abilities** ready, affordable upgrades, or victory/defeat) | `fast_forward?`, `timeout_s=600` |
| `start_round` | Start without waiting (for setting up while it runs) | — |
| `wait_for_round_end` | Wait for the current **Round** | `timeout_s` |
| `wait_for_match_end` | Wait for victory or defeat (auto-start play) | `timeout_s` |
| `set_fast_forward` / `set_auto_start` | Toggle | `on` |

### 3.4 Menus and Match flow

| Tool | Purpose | Key params |
|---|---|---|
| `start_match` | From any menu **Screen**: pick **Hero** (optional), **Map**, **Difficulty**, **Mode**, start | `map`, `difficulty`, `mode="Standard"`, `hero?`, `overwrite_save=false` |
| `continue_saved_match` | Continue the saved **Match** on a **Map** | `map` |
| `choose_hero` | Set the **Hero** for new **Matches** via hero select | `hero` |
| `restart_match` / `quit_to_menu` | Restart (a new **Match**) / leave | — |
| `enter_freeplay` | From the victory **Screen** | — |
| `continue_after_defeat` | **Purchase**: the defeat **Screen**'s **Monkey Money** continue | `confirm?` |

### 3.5 Purchases (menus; each needs a quote, then `confirm: true`)

`buy_monkey_knowledge(item, confirm?)`, `buy_upgrade(tower_type, upgrade, confirm?)` (tower XP), `buy_hero(hero, confirm?)`, `buy_power(power, quantity=1, confirm?)`, `unlock_tower_type(tower_type, confirm?)`. Without `confirm: true` each returns `{item, price, currency, balance, balanceAfter, expiresInSec}` and changes nothing. With it, the mod re-reads the price, presses the game's own buy button, re-reads the **Profile** and reports the change.

### 3.6 Debug (registered only with `BTD6_MCP_DEBUG=1`)

`ui_inspect(root?)`, `ui_click(path)` (an **Action**: gated like any other).

### 3.7 Tool → protocol mapping

Every tool is one op of the same name, except: `play_round` → `start_round` + `wait{until: round_end, sinceSeq}` (one op `play_round` in the mod does both, so `sinceSeq` is taken on the main thread); `screenshot` → op `capture` then `GridOverlay` in Node; `get_events` → no op (Node only). `ToolRunner` is the same code for all of them.

## 4. Usage examples

Numbers are illustrative, not game data.

### (a) CHIMPS game, Dart Monkey to 0-0-2, play one Round

```
Claude → look {}
        ← Screen: main menu. Actions allowed. Not in a Match.
Claude → start_match { map: "Monkey Meadow", difficulty: "Hard", mode: "CHIMPS" }
   TS  → POST /v1/op/start_match {"map":"Monkey Meadow","difficulty":"Hard","mode":"CHIMPS"}
   mod   NameResolver: "Monkey Meadow" → MonkeyMeadow; ScreenRoutes main_menu → (none); FrameScript:
         BeginMatch, Until(screen == in_match && !transitioning)
       ← {"ok":true,"pending":{"waitId":"w-3","progress":{"stage":"loading"}}, ...}
   TS  → POST /v1/op/wait {"waitId":"w-3"}
       ← {"ok":true,"result":{"started":true},"screen":{"id":"in_match","phase":"between_rounds"},
          "match":{"id":"m-7f3a","mode":"CHIMPS","actionsAllowed":true},"board":{"cash":650,"lives":1,"round":6,"towers":[]}}
        ← Match m-7f3a: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 next. Cash 650, Lives 1. No Towers.
Claude → place_tower { tower_type: "dart", at: { x: -40, y: 20 } }
   mod   NameResolver "dart" → DartMonkey; FrameScript: Place → Until(ticket accepted, 30 frames)
        ← Placed Dart Monkey #1 at (-40, 20) for 255. Cash 395. Next tiers: top 140, mid 115, bottom 330.
Claude → upgrade_tower { tower: 1, to: "0-0-2" }
   mod   UpgradePlanner 0-0-0 → 0-0-2: [bottom, bottom]. Step 1: UpgradeQuote(1,3) = 85 ok → Upgrade → accepted.
         Step 2: UpgradeQuote(1,3) = 230 ok → Upgrade → accepted.
        ← Dart Monkey #1 now 0-0-2 (paid 85 + 230). Cash 80.
Claude → play_round {}
   TS    progress: "Round 6 running… 0 lives lost" every poll
        ← Round 6 done. Lives 1 (lost 0). Cash 80 → 312 (+232). Round 7 next.
          Affordable now: #1 top 140, mid 115.
```

Five tool calls, none of them a separate state read. If the placement had been on the **Track**: `placement_invalid`, "On the Track. Nearest valid: (-40, 28), (-36, 24). Retry place_tower with one of these."

### (b) Buy a Monkey Knowledge item

```
Claude → buy_monkey_knowledge { item: "More Cash" }
   mod   ScreenRoutes main_menu → [Open(KnowledgeMainUI)]; select the item through the tree's own click;
         ShownPrice → 1 Knowledge Point; PurchaseDesk.Quote
        ← Quote: Monkey Knowledge "More Cash" costs 1 Knowledge Point. You have 3; after: 2.
          Nothing bought. Call buy_monkey_knowledge again with confirm: true within 120 s to buy.
   (Claude asks the user; the user agrees)
Claude → buy_monkey_knowledge { item: "More Cash", confirm: true }
   mod   PurchaseDesk.Confirm: quote live, ShownPrice still 1 → PressBuy (button + popup OK) →
         Until(profile shows item owned) → re-read Profile
        ← Bought "More Cash" for 1 Knowledge Point. Knowledge Points 3 → 2.
```

From inside a **Match** the first call fails: `wrong_screen`, "Purchases happen in menus. Call quit_to_menu first (this leaves the Match)."

### (c) An Action in a race

```
Claude → look {}
        ← In a Match: race "Bloon Sprint". Actions are NOT allowed here (Flaggable Mode); you can still read.
Claude → place_tower { tower_type: "Dart Monkey", at: { x: 0, y: 0 } }
   mod   Dispatcher job: Mode().canGetFlagged = true → ActionGate.Decide(Action, facts) = Refuse
        ← {"ok":false,"error":{"code":"action_refused","details":{"reason":"flaggable_mode","mode":"Race"}}, ...}
        ← Refused: this is a race, a Flaggable Mode. Running Actions here can get the account flagged,
          so btd6-mcp only reads. look, look_tower and screenshot still work.
```

The gate runs before the op, so nothing reaches the game's input layer.

## 5. Test strategy at each seam

**Core, through `Dispatcher.Handle` with `FakeGame` + `ManualFrames` + `FakeClock` (xUnit).** This is the main test surface; the interface is the test surface. One test class per op family, each asserting envelopes, not internals:
- gate: every `Action` and `Purchase` op refused when `FakeGame.Mode.canGetFlagged`; every `Read` op allowed (a table-driven test over `OpTable` so new ops are covered automatically);
- screens: each op from each **Screen** gives a result or `wrong_screen` with the right `needed`; `busy` while transitioning;
- multi-frame: `place_tower` resolves when the fake fires the callback at frame 3, times out at frame 31, returns `pending` past `maxBlockMs` and is collected by `wait`;
- `upgrade_tower` to 0-0-2 with the second step refused gives `upgrade_blocked{reachedTiers:"0-0-1"}`;
- **Purchases**: no confirm → quote, no `PressBuy`; confirm without quote → `quote_required`; price changed → `price_changed`, no `PressBuy`; expiry with `FakeClock`;
- waits: `RoundEnded` appended between `start_round` and the wait registration is still seen; restart cancels.
`ActionGate`, `UpgradePlanner`, `PlacementAdvisor`, `NameResolver`, `ScreenRoutes`, `AffineFit` get a few direct tests each only where a table is clearer (fit residuals, name folding); otherwise they are covered through `Dispatcher`.

**`Endpoint` (local-substitutable).** Real `HttpListener` on an ephemeral loopback port with a temp `connection.json`: 401 on wrong token, 426 on protocol mismatch, 404 on unknown op, concurrency (20 parallel calls drained by a test pump thread standing in for `OnUpdate`).

**`IGame` / `Il2CppGame` (true external).** Not unit-tested; it cannot load. Three substitutes: (1) the adapter is kept thin so review covers it; (2) a CI grep test fails on any banned call from research §5 (`AddCash`, `SetRound`, `ignorePlacementChecks: true`, `powerManager.Activate`, `ContinueFromCheckpoint`, `Btd6Player.Save`…); (3) a manual smoke script (`scripts/smoke.ts`, against the live game through `HttpBridge`) runs example (a), the quote half of (b), and the read half of (c), and records envelopes as fixtures.

**Protocol contract (both sides).** `protocol/fixtures/*.json` holds envelopes recorded by the smoke script (hand-trimmed to remove game data per ADR 0006). xUnit asserts the C# `Contract` DTOs serialise to the same shapes; Vitest asserts the zod envelope parsers accept them and `FakeBridge` produces the same shapes for the same ops. A drift on either side fails CI on that side.

**TS server (in CI, no game).** `createServer({bridge: new FakeBridge(), fetch, clock})` driven by `@modelcontextprotocol/client` through `createMcpHandler` (2026-07-28) and `InMemoryTransport` (2025-era), research 05 §6.2. Scenario tests replay examples (a)-(c) as tool calls and assert the **Turn Report** text and `structuredContent`. `Narrator` and `NextStep` get table tests (snapshot pairs → diff lines; codes → hints). `LongWait` with fake timers (progress count, cap, abort). `HttpBridge` against a tiny Node `http` server (local-substitutable): token file re-read, `busy` retry, `ECONNREFUSED`. `GridOverlay.project`/`svg` pure tests; one sharp test on a 64×64 JPEG. `EventsClient` with fixture fetch. One stdio smoke test spawns `dist/index.js` to catch stdout pollution.

## 6. Trade-offs

**Where leverage is high**
- `Dispatcher` and `ToolRunner`: about 40 ops and tools each get screen checks, the gate, timeouts, pending waits, board attachment and error hints from one module per side. Fix once, fixed everywhere.
- `Narrator`: removes the read after every **Action**, the single most repeated call in the obvious design, and surfaces changes Claude did not cause (a **Hero Level**, a ready **Ability**).
- `play_round` and `upgrade_tower(to:)`: collapse the two commonest multi-call sequences into one call each; the planner's ordering is tested once.
- Errors that name the next tool and give nearest valid positions or name suggestions cut retry loops, which cost the most turns in practice.
- `FrameScript`: multi-frame sequencing, the riskiest logic, is tested without the game.

**Where it is thin**
- `IGame` is wide (~35 methods) and each adapter method is shallow. That is deliberate (put behaviour above the seam), but it means `FakeGame` is a large fake, and its fidelity to the real game is checked only by the smoke script and recorded fixtures. A game update that changes behaviour, not names, will pass CI.
- ~38 tools cost tokens in every context (estimate 6-8k for descriptions and schemas) and give more names to choose from. Mitigation: grouped names (`place_*`, `upgrade_*`, `buy_*`), the "Use when" first line, and `look` answering "what can I do here". A host that supports tool-list changes could hide menu tools during a **Match**; not in v1 because hosts cache tool lists inconsistently.
- Per-hero tools (`geraldo_*`, `corvus_*`) age: a new **Hero** with a panel needs a new tool or falls back to `press_hero_panel_button`. Accepted, because Geraldo and Corvus are common and their parameters (item, spell) differ from a button press.
- `board` on every response: ~2 KB per call on loopback (cheap) but a `Narrator` that renders it wrongly misleads on every turn; its table tests are the most important TS tests.
- Implicit menu routing in `start_match` and **Purchases** hides **Screen** changes; a route that half-completes leaves the game on an intermediate **Screen**. Every response reports `screen`, and routes never leave a **Match** implicitly.
- `PurchaseDesk` quotes live in mod memory: a mod reload loses them, so Claude must re-quote. That is the safe direction.

**Rejected here**
- A batch tool (`do_turn([...actions], then: play_round)`): fewer calls, but a second way to do everything, partial-failure semantics, and a less obvious choice. Single-intent tools plus `play_round` are the default.
- Claude-chosen **Tower** nicknames: friendlier than **Tower Ids**, but a new glossary term and per-**Match** state in TS. **Tower Ids** are small numbers in every report.

**Open questions this design adds**
- "Loadout" in the v1 scope has no glossary entry, and research 04 §3.4 leaves it unconfirmed. This design treats it as **Hero** choice in `start_match`/`choose_hero` until it is defined.
- Whether `play_round`'s default 600 s cap suits CHIMPS late **Rounds** at normal speed, or should scale with `fast_forward`.
