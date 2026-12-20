# btd6-mcp design (v1): the design we build

Status: chosen, 2026-12-19. This file replaces the four alternatives as the plan of record. The alternatives stay beside it as the record: [alt-1-minimal](alt-1-minimal.md), [alt-2-flexible](alt-2-flexible.md), [alt-3-common-caller](alt-3-common-caller.md), [alt-4-ports-adapters](alt-4-ports-adapters.md).

Domain terms in bold come from [GLOSSARY.md](../../GLOSSARY.md). Architecture terms (module, interface, depth, seam, adapter, leverage, locality) are used as in the codebase-design skill. Settled decisions: ADR 0001-0008. Where research §3.8 disagrees with ADR 0005 (refusing bosses, CT and leaderboard events as well), the ADR wins: only `CanGetFlagged()` refuses.

Two terms this design needs that the glossary lacks. Record them with the domain-modeling skill before the first code lands:
- **Screen** *(proposed)*: the game view the player is on (main menu, map select, hero select, Monkey Knowledge, in a **Match**, victory, defeat, loading). Every response names it.
- **Turn Report** *(proposed)*: what a tool returns after any call made during a **Match**: the outcome, the **Cash**, **Lives** and **Round**, and what changed on the board since the previous report.

## 0. The design in one paragraph

The spine is alt-4. The game sits behind a port with two verbs, `Observe(lenses)` and `Actuate(primitive)`. Every behaviour that takes more than one frame is a **Plan**: a pure C# iterator in a game-free Core project that reads observations and yields primitives. A game update that renames IL2CPP members therefore changes one project, `Btd6Mcp.Game`, and nothing above it. The bridge protocol has five endpoints (`hello`, `observe`, `run`, `await`, `cancel`), not one per tool. On top of that spine sit alt-3's tool surface (about 30 tools, each named for one thing a player does, with `play_round`, `upgrade_tower(to: "0-0-2")`, a board attached to every in-**Match** response, and errors that name the next tool to call) and alt-2's probes (each lens and primitive checks at startup that its IL2CPP members exist, so a game update degrades one capability, not the whole mod). One set of protocol cassettes and scenario files (alt-1, alt-4) feeds xUnit, Vitest, an end-to-end CI job against a fake host, and the manual live conformance run.

```
Claude ─MCP stdio─▶ TS server ─HTTP /v1─▶ Endpoint ─▶ Dispatcher ─▶ PlanRunner ─▶ Plan (iterator)
                    ToolCatalog            token,       screen check,  main-thread     │ yields Observe/Actuate
                    Runner, Narrator       version      gate by kind,  queue, Slots,   ▼
                    Bridge port                         board attach   tickets      GatedWorld ─▶ IGameWorld
                                                                                                 ├ GameWorld (IL2CPP)
                                                                                                 └ FakeWorld (tests, FakeHost)
```

## 1. Module map

Dependency categories, per DEEPENING.md: **(1)** in-process, **(2)** local-substitutable, **(3)** remote but owned, **(4)** true external.

### 1.1 Mod (`mod/`, C# net6.0, GPL-3.0)

| Project | References | Purpose |
|---|---|---|
| `Btd6Mcp.Core` | BCL only | All behaviour: transport, protocol, dispatch, gate, Plans, Purchase desk, journal, name resolution, affine fit, DTOs |
| `Btd6Mcp.Game` | Core, Mod Helper 3.6.15, Il2Cpp stubs | **The only project that touches IL2CPP**: `GameWorld`, `MelonFrameHost`, hooks into the journal, the `BloonsTD6Mod` entry class |
| `Btd6Mcp.Testing` | Core | `FakeWorld`, `ManualFrames`, the scenario loader, the cassette recorder |
| `Btd6Mcp.FakeHost` | Core, Testing | A console exe that serves Core and FakeWorld on a real loopback port, for the TS end-to-end CI job |

xUnit references Core and Testing, never Game. CI compiles Game against `doombubbles/btd6-ci-dependencies` stubs and runs nothing from it (ADR 0006).

#### Core modules

| Module | Interface | Hides | Dependencies | Adapters |
|---|---|---|---|---|
| **Endpoint** | `Start(ConnectionInfo, Func<WireRequest, Task<WireResponse>>)`, `Stop()` | `HttpListener` on `127.0.0.1:7643` and the `localhost` then `TcpListener` fallbacks (research §3.3), the one background thread, size limits, `connection.json` creation (32-byte token, `{port, token}`), constant-time token compare. Never touches a game object (ADR 0003) | sockets, file system (2) | internal seam `IListener`: `HttpListenerAdapter` and `TcpLoopbackAdapter`, both production fallbacks |
| **Dispatcher** (deep) | `Task<WireResponse> Handle(WireRequest)`; never throws | Version check, routing of the five endpoints, JSON, resolving a Plan name in `PlanCatalog`, the `waitMs` race, error mapping, and *inside the main-thread job*: reading `screen`, the required-Screen check, the gate by Plan kind, attaching `screen`, `board` and `seq` to every envelope | PlanRunner, PlanCatalog (1) | — |
| **PlanRunner** | `Ticket Submit(PlanSpec, args, deadline)`, `Task<TicketState> Await(ticket, waitMs)`, `Cancel(ticket)` (any thread); `Tick(budget)` (main thread, from `OnUpdate`) | The `ConcurrentQueue` of jobs, `TaskCompletionSource` with `RunContinuationsAsynchronously`, the per-frame budget, Slots (one exclusive Slot for Action and Purchase Plans; Reads and Waits share the shared Slot), deadlines in frames and wall time, ticket retention (60 s), `CancelPrime` when a cancelled Plan has a prime open, turning an exception in a step into `game_exception`. Each Plan runs as one coroutine started from inside its job via `IFrameHost.Start` (ADR 0003) | `IGameWorld` (4), `IFrameHost` (4) | — |
| **PlanCatalog** (deep) | `Resolve(name, JsonElement args) → PlanSpec \| error`. `PlanSpec = {Kind: Read\|Wait\|Action\|Purchase, RequiredScreens, Slot, Run(PlanContext) → IEnumerable<Step>}`. `Step` = `Observe(lenses) \| Actuate(primitive) \| Frames(n) \| EndOfFrame \| Progress(json) \| Done(json) \| Fail(error)` | Every multi-step flow: diffing **Tower Ids** to find a new **Tower**; upgrading to target **Tiers** one step at a time with a fresh price before each; Prime then Commit, with a check that exactly one owned item was consumed; menu routing; settle detection (no transition, no loading, for 5 frames); waits over the Journal; the two Purchase phases | IGameWorld through `PlanContext`, Journal, PurchaseDesk, the helpers below (1) | — |
| ↳ UpgradePlanner | `Plan(Tiers now, Tiers target) → [path] \| Invalid` | Step order (one **Upgrade Path** to its target before the next, lowest first). No crosspath or price rules (ADR 0006): each step asks the game and the Plan stops at the first refusal, reporting the **Tiers** reached | (1) | — |
| ↳ ScreenRoutes | `Plan(Screen from, Screen to) → [MenuStep] \| Unreachable(hint)` | The small graph of menu **Screens**. Leaving a **Match** is never planned implicitly: from `in_match` the answer is `Unreachable{hint: "quit_to_menu"}` | (1) | — |
| ↳ PlacementAdvisor | `Nearest(pos, canPlace, count=3)` | Spiral sampling at 4-unit steps to 40 units, clipped to the board, capped at 200 probes per frame | (1) | — |
| ↳ NameResolver | `Resolve(input, live names) → Exact \| Unique \| Ambiguous \| Unknown(suggestions)` | Case, space and punctuation folding, display name vs id, edit-distance suggestions, all against names read live (ADR 0006) | (1) | — |
| ↳ UiPaths | data: the GameObject paths and expected texts of the buy buttons and **Hero Panel** buttons | A layout change after a game update is a data fix here. Not game content, so ADR 0006 is not touched | (1) | — |
| **ActionGate** + **GatedWorld** | `Decide(kind, ModeFacts) → Allow \| Refuse`; `GatedWorld : IGameWorld` decorates the world | ADR 0005: Reads and Waits always pass; Actions and Purchases are refused when `ModeFacts.canGetFlagged`. The Dispatcher refuses by Plan kind before the Plan starts (a fast, clean refusal), and `GatedWorld` re-reads the `screen` lens before *every* action primitive. So a menu Plan that lands in a race lobby is stopped at its next primitive, and no new Plan can forget the gate | (1) | `GatedWorld(GameWorld)` in production, `GatedWorld(FakeWorld)` in tests |
| **PurchaseDesk** | `Issue(item, price, currency, balance) → Quote`, `Redeem(quoteId, item, priceShownNow) → Proceed \| PriceChanged(newQuote) \| Expired \| Unknown` | Quote ids bound to the item and price, single use, 120 s expiry, cleared when the **Screen** leaves the shop or the mod restarts. There is no way to commit without a quote id | `IFrameHost.Now` (1) | — |
| **Journal** | `Append(GameEvent)` (main thread), `long Seq`, `Since(seq)` | A sequence-numbered ring of `RoundStarted(n)`, `RoundEnded(n)`, `Leaked(layers)`, `Victory`, `Defeat`, `TowerPlaced/Upgraded/Sold`, `AbilityCast`, `HeroLevelled`, `MatchStarted/Restarted/Quit`. Waits match on `seq > sinceSeq`, so an event that fires before the wait is registered is not missed | (1) | written by `GameWorld`'s hooks or by `FakeWorld` |
| **AffineFit** | `Fit([(world, px)]) → {worldToPixel[6], residualPx}` | Least squares, the worst outlier dropped, the vertical flip of `ReadPixels` (ADR 0008) | (1) | — |
| **Contract** | records only | Every DTO that crosses the protocol or the port: `ScreenView`, `ModeFacts`, `BoardView`, `TowerView`, `TowerTypeView`, `HeroView`, `ProfileView`, `Quote`, `Envelope`, `ErrorBody`, `Primitive`, `Receipt` | — | — |

#### The game seam: `IGameWorld`

```csharp
public interface IGameWorld {
    Observation Observe(LensSet lenses);       // main thread, one frame, plain DTOs out
    Receipt     Actuate(Primitive p);          // main thread, issues one Player Path input, never blocks
    Capabilities Probe();                      // which lenses and primitives work in this game build
}
```

- Invariants: main thread only; nothing returned or kept is an IL2CPP or Unity type; objects are looked up again by **Tower Id** on every call (ADR 0003). An `Actuate` outcome appears in a later `Observation.receipts[id]` as `pending | accepted(newTowerId?) | rejected(reason)`, filled by the game's own `Action<bool>` callbacks or by watching `bridge.actions` drain.
- **Lenses** (12): `screen` (the **Screen**, an open popup with its text and buttons, transitioning and loading flags, `ModeFacts` with `canGetFlagged` and `accountFlagged`), `match`, `board` (the compact per-**Tower** view attached to every in-**Match** envelope), `tower(id)` (next price and allowed-or-why per **Upgrade Path**, **Targeting** options, **Abilities** with cooldowns and each one's **Ability Target** (`none`, `tower` or `tower_then_position` with the valid **Tower Ids**, `position`, `other`), the game's input class (`inputMode`) and, when `use_ability` cannot use it in this build, why (`unsupported`), sell value, **Paragon Degree**), `tower_types` (every **Tower Type**, `locked` flagged, cost at this **Difficulty**), `placement(type, pos)`, `map` (**Placement Areas** and **Track** in **World Positions**), `hero` (**Hero Level**, and the **Hero Panel** as a list of controls `{id, kind: button|shop_item|spell|mode, label, price?, available, reason?}`), `inventory` (owned **Powers** and **Insta Monkeys**), `profile`, `names(kind)`, `ui(path?)` (the active screen's buttons, used by Purchase Plans and the debug tool).
- **Primitives** (a closed set of about 20): `Place(type, pos)`, `Upgrade(id, path)`, `UpgradeParagon(id)`, `Sell(id)`, `SetTargeting(id, targeting)`, `SetTargetPoint(id, pos)`, `ActivateAbility(id, ability)` (no **Ability Target**), `PrimeAbility(id, ability, target)` (presses the **Ability**'s own button, which opens the game's **Targeting Mode**), `PanelControl(id, control, pos?)`, `Prime(kind ∈ power|insta|shop_item, item)`, `Commit(pos, onTower?)` (also the pick of a primed **Ability**'s target, made with the cursor events that **Ability**'s input class commits on: a click, a press, the Placement Ghost, or Redeploy's press-then-place; `AbilityInputs` in Core maps each class, research 09; and the click on a primed **Power**, committed the way its input class needs: the game's own `CursorUp` for a **Power** with no position or one on the **Track**, the Placement Ghost and `TryPlace` for one placed like a **Tower**; `PowerInputs` in Core maps each **Power**, research 10), `CancelPrime`, `StartRound`, `SetFastForward(bool)`, `SetAutoStart(bool)`, `OpenMenu(name)`, `CloseMenus`, `PressButton(uiPath)`, `LoadMatch(map, difficulty, mode)`, `ContinueSave(map)`, `Restart`, `QuitToMenu`, `Capture(samplePixels)`.
- **ADR 0004 by type:** there is no primitive for `AddCash`, `SetRound`, `powerManager.Activate`, `ContinueFromCheckpoint`, a cost override or `ignore*Checks`. A Plan cannot express a cheat. A CI grep over `Btd6Mcp.Game` for the banned list in research §5 backs this up.
- **Probe** (from alt-2): each lens and primitive in `GameWorld` declares the interop members it needs and checks them by reflection at startup and at each **Match** start. A failure marks that capability `degraded` with a reason. Plans that need it fail with `unsupported`; everything else keeps working. `FakeWorld` can be told to report any capability as degraded.

| Port | Category | Production adapter | Test adapter | Why both are real |
|---|---|---|---|---|
| `IGameWorld` | 4 | `GameWorld` (Game), wrapped in `GatedWorld` | `FakeWorld` (Testing): **Screens**, popups, **Cash**, **Lives**, **Rounds** that advance on frame ticks, **Towers**, prices, scripted refusals and late callbacks, a Flaggable switch, a Purchase shelf, degraded capabilities | The game cannot load in a test; FakeWorld also powers FakeHost |
| `IFrameHost` (`Start(IEnumerator<FrameYield>)`, `long Frame`, `double Now`) | 4 | `MelonFrameHost`: `MelonCoroutines.Start`; `FrameYield.EndOfFrame` becomes `WaitForEndOfFrame` | `ManualFrames`: the test calls `Step(n)`; time advances deterministically | Every wait, timeout and callback test needs control of frames and time |

#### Game project modules (thin by design)

- **`GameWorld : IGameWorld`**, split by file into one lens or primitive family each (`ScreenLens`, `BoardLens`, `TowerTypesLens`, `HeroLens`, `ProfileLens`, `PlacePrimitives`, `PrimePrimitives`, `MenuPrimitives`, `CapturePrimitive`, ...). Each is a projection or a few lines over `InGame.instance.bridge`, `InputManager`, `MenuManager`, `CorvusManager` and `Btd6Player`, following research §3.4: checks on, no cost override, prime-then-commit for **Powers**, **Insta Monkeys** and Geraldo items, the game's own buy buttons for **Purchases**. Returns `Busy` facts in `screen` while `InGame.instance` or `Game.instance` is null or `MenuManager.IsTransitioning` is set.
- **`MelonFrameHost : IFrameHost`**.
- **`ModEntry`** (`BloonsTD6Mod`): the composition root. `OnApplicationStart` builds Core with `GatedWorld(new GameWorld())` and starts Endpoint. `OnUpdate` calls `runner.Tick(4 ms)`. Mod Helper hooks (`OnRoundStart`, `OnRoundEnd`, `OnVictory`, `OnDefeat`, `OnMatchStart`, `OnRestart`, `OnMatchEnd`, `OnTowerPlaced/Upgraded/Sold`, `OnAbilityCast`) append DTO events to the Journal.

When a game update renames members, the change lands in one `GameWorld` file, `hello.capabilities` says which capability is broken until it is fixed, and no Plan, tool or test above the seam changes. That is the locality this design buys.

### 1.2 TS server (`server/`, Node, MIT)

| Module | Interface | Hides | Dependencies | Adapters |
|---|---|---|---|---|
| **Bridge** (port) | `hello()`, `observe(lenses, args)`, `run(plan, args, {waitMs, confirm?, quoteId?})`, `await(ticket, waitMs)`, `cancel(ticket)`. Each returns `Envelope`. Throws only `BridgeUnavailable` | Finding `connection.json` (`BTD6_MCP_TOKEN`/`BTD6_MCP_PORT`, then `BTD6_GAME_DIR`, then the default Steam path), re-reading it on each connect and once after a 401, keep-alive `fetch`, the `hello` cache invalidated when `session` changes | the mod (3) | `HttpBridge` (production); `FakeBridge` (tests: replays `protocol/cassettes/*.jsonl`, an unmatched request fails the test; also takes scripted envelopes for cases no cassette covers) |
| **ToolCatalog** | a frozen array of `ToolSpec {name, title, description, input: zod, annotations, route: {observe: lenses} \| {run: plan} \| {node}, toWire(args)}` | Every string Claude sees. One description template: "Use when ...", the **Screen** it needs, what it returns | (1) | — |
| **Runner** (deep) | `register(server, catalog, deps)`; one generic handler serves every tool | zod validation; capability check against `hello.plans` and `hello.capabilities` (`unsupported_by_mod` or `unsupported` with the reason); the ticket loop (≤ 25 s per `await`, until the tool's `timeoutSec`); MCP progress notifications from `progress`; `cancel` on the MCP abort signal; `busy` and `not_settled` retries up to 5 s; turning envelopes into results via Narrator and NextStep; the "confirm purchases" setting that adds `_meta["anthropic/requiresUserInteraction"]` (research §3.7); stderr-only logging | Bridge (3), Narrator, NextStep, Vision, OpenData, Wiki | — |
| ↳ Narrator | `report(tool, envelope) → {text, structuredContent}` | The last `board` seen per **Match** id and the diff to the new one: **Towers** added, sold or upgraded, **Hero Level** changes, **Abilities** now ready, **Cash**/**Lives**/**Round** deltas, including changes Claude did not cause; "affordable now" from the board's next-tier prices; the full board only in `structuredContent`. This is the **Turn Report** | (1) | — |
| ↳ NextStep | `hint(error, screen) → string` | Error code and needed **Screens** → the tool to call next. The mod reports facts; only TS knows tool names | (1) | — |
| **Vision** | `compose(jpeg, fit, {gridStep, longEdge}) → {png, legend}` | Resize to a 1568 px long edge (2576 max), correct the fit for the resize, an SVG grid of **World Position** lines and labels through the fit, a warning when `residualPx` is large | sharp (2, runs in CI) | — |
| **OpenData** (port) | `current(kinds?) → EventSummary[]` | `data.ninjakiwi.com/btd6/{races,bosses,ct,odyssey,challenges/filter/daily}`, a 10-minute cache, partial failure as `stale: true` | Ninja Kiwi (4) | `NkOpenData` (fetch); `FixtureOpenData` (hand-made JSON shaped like the API, ADR 0006) |
| **Wiki** (port) | `search(query, limit) → WikiHit[]`, `outline(page) → WikiOutline`, `section(page, index) → WikiPageText` | The **Bloons Wiki**'s MediaWiki API (`bloons.fandom.com/api.php`, `list=search`, `parse` with `prop=sections` and `prop=wikitext&section=N`, `formatversion=2`), a 1-hour cache of at most 200 answers (least recently used out first), a 10 s timeout, a generic User-Agent; wikitext to plain text and the 12,000-character cap live beside it in `wiki/answers.ts` and `wiki/wikitext.ts` | Bloons Wiki (4) | `BloonsWiki` (fetch); `FixtureWiki` (hand-made wikitext, ADR 0006) |
| **main.ts** | composition root | `serveStdio(createServer)`, env settings | — | — |

No `Clock`, `Raster` or `ConnectionSource` ports: Vitest fake timers, real sharp and a temp directory cover them without a second adapter, so a port would be a hypothetical seam (alt-4 said as much about `Raster`).

## 2. Bridge protocol (v1)

### 2.1 Transport and endpoints

All requests are `POST http://127.0.0.1:7643/v1/<endpoint>` with a JSON body, `Authorization: Bearer <token>` and `X-Btd6Mcp-Protocol: 1.<minor>`.

| Endpoint | Body | Reply |
|---|---|---|
| `hello` | `{}` | `{protocol: "1.0", mod, game: "58.2", modHelper: "3.6.15", worksOn: "58.2", session: "<boot id>", plans: [{name, kind}], lenses: [...], capabilities: {"lens.hero": "ok", "prim.Prime.shop_item": {"degraded": "InputManager.PrimeTowerShopItem not found"}, ...}, tryUnproven?: true}` (`tryUnproven` only while the mod's `try-unproven` switch turns on the Ability Targets not proven live) |
| `observe` | `{lenses: ["match", "board"], args?: {tower: 7, placement: {type, x, y}}}` | envelope with `data: {match, board, ...}`. One main-thread job, one frame |
| `run` | `{plan, args, waitMs?: 0..25000, confirm?, quoteId?}` | envelope with `result` if done within `waitMs`, else `pending: {ticket, progress?}` |
| `await` | `{ticket, waitMs: 0..25000}` | the same envelope: `pending`, `result` or `error` |
| `cancel` | `{ticket}` | envelope; the Plan stops at its next step and any open prime is cancelled |

HTTP status covers transport and protocol only: `401 unauthorized`, `400 bad_request` (schema, with JSON pointers), `404 unknown_plan`, `426 protocol_mismatch`, `500 internal`. Every game outcome, refusals included, is `200` with an envelope, so TS has one parser.

### 2.2 Envelope

```jsonc
{ "ok": true,                                    // or false with "error"
  "result": { "towerId": 7, "cost": 255 },       // op-specific; absent while pending
  "pending": null,                               // or { "ticket": "t9", "progress": { "round": 7, "livesLost": 0 } }
  "screen": { "id": "in_match", "phase": "between_rounds", "transitioning": false, "popup": null,
              "mode": { "map": "MonkeyMeadow", "difficulty": "Hard", "mode": "CHIMPS", "flaggable": false } },
  "match":  { "id": "m-7f3a", "actionsAllowed": true },
  "board":  { "cash": 395, "lives": 1, "round": 6, "lastRound": 100, "speed": "normal", "autoStart": false,
              "towers": [ { "id": 7, "type": "DartMonkey", "tiers": "0-0-0", "at": {"x": -40, "y": 20},
                            "targeting": "First", "next": [140, 115, 85], "sell": 178, "abilitiesReady": [] } ],
              "hero": null },
  "seq": 1042,                                   // Journal sequence at reply time
  "error": { "code": "...", "message": "...", "retryable": false, "details": {} } }
```

`screen` is read in the same frame as the reply, on every response. `board` is attached whenever `screen.id` is `in_match`, `victory` or `defeat` (about 2 KB on loopback).

### 2.3 Error codes (closed set; a new code is a minor bump)

| Code | When | `details` | Retryable |
|---|---|---|---|
| `wrong_screen` | The Plan needs another **Screen** and may not route there itself | `expected[]`, `actual`, `suggest` (a Plan name) | no |
| `not_settled` | Loading, a menu transition, singletons null | `retryAfterMs` | yes |
| `unexpected_popup` | A popup the Plan did not open. Never auto-dismissed | `title`, `body`, `buttons[]`, `accountDecision?` (true for an **Account Decision**) | no |
| `busy` | An exclusive Action or Purchase Plan is running | `ticket`, `plan` | yes |
| `refused_flaggable_mode` | ActionGate (ADR 0005) | `mode`, `readsAllowed: true` | no |
| `unknown_name` | NameResolver found none or several | `kind`, `suggestions[]` | no |
| `rejected_by_game` | The game's own check said no on the **Player Path** | `reason ∈ cannot_afford \| invalid_placement \| locked \| not_ready \| none_owned \| tower_limit \| tier_blocked \| tier5_taken \| invalid_target \| ui_changed \| other` (`invalid_target`: the game kept an **Ability**'s **Targeting Mode** or Placement Ghost open after the pick, with `tower`, `validTargets` and the game's `raw` reason; `refusedBy: "mod"` when the Plan refused it from what the game reported, before anything reached the game), plus `price`/`have`, `nearest[]` (placement), `reachedTiers` and `heldBy` (upgrade; `heldBy` is the Tower holding a taken Tier 5), `raw` | no |
| `confirmation_required` | Purchase phase 1: the normal first answer. Also `press_popup` on an **Account Decision** without `userDecision: true`: ask the user which button, then call again | `quote: {quoteId, item, price, currency, balance, balanceAfter, expiresInSec}`; or `{title, buttons[], reason: "account_decision"}` | no |
| `quote_expired` / `price_changed` | Phase 2 found an old quote or a different price; nothing bought | `quote` (a fresh one) | no |
| `save_exists` | `start_match` on a **Map** with a saved **Match** and `onSave: "refuse"` | `map`, `round` | no |
| `unsupported` | A capability the Plan needs is `degraded` | `capability`, `reason`; for `use_ability` also `inputMode`, and `unproven: true` when the Ability's input class is built but has not run live (nothing is broken; without it the game build broke the capability) | no |
| `wait_timeout` | A Plan's own deadline passed; the game is untouched, calling again resumes | `round`, `lives`, `cash`, `popup?` (`{title, body, buttons[]}` of a popup or full-screen overlay open over the game, which pauses it; the message names its `dismiss_popup` call) | yes |
| `cancelled` | `match_restarted`, `match_quit`, `mod_restarted` or `client` | `reason` | no |
| `game_exception` | An exception inside a step; the Plan ends, the next one runs | `type`, `frame` | no |

TS adds `mod_not_running` (connection refused or no `connection.json`), `token_mismatch` (401 after re-reading the file) and `unsupported_by_mod` (Plan missing from `hello.plans`).

### 2.4 Long waits and multi-frame actions

One mechanism for both. Every Plan has a default deadline (`place_tower` 5 s, `start_match` 60 s, `play_round` from `timeoutSec`). `run` blocks up to `waitMs`. A fast Plan (a placement takes 2-5 frames) answers directly. A slow one returns `pending{ticket}` and keeps running on the main thread while the TS Runner calls `await` in steps of 25 s or less, forwarding `progress` as MCP progress notifications. A dropped HTTP connection never cancels a Plan; only `cancel`, the deadline, or a **Match** restart or quit does. Waits resolve early on `Victory` or `Defeat` and report which (`ended: "defeat"`), which is a result, not an error. `play_round` takes `sinceSeq` on the main thread *before* `StartRound`, so a fast **Round** cannot end unseen.

### 2.5 The game on the wrong screen

Each `PlanSpec` declares `RequiredScreens`. The Dispatcher checks them inside the job, so the check reflects the frame the Plan would run in. Then:
1. `transitioning` or loading: the Plan waits up to 10 s to settle, then fails `not_settled`.
2. Menu Plans (`start_match`, `continue_save`, `choose_hero`, `purchase`) route themselves between menu **Screens** with ScreenRoutes. They also start on the title screen: the first hop presses START (the reserved path `title:start`, which GameWorld answers with the game's own `TitleScreen.OnPlayButtonClicked()`) and expects the main menu. A popup on the title screen (the Modded Client one) blocks START like any input. From `in_match` they fail `wrong_screen` with `suggest: "quit_to_menu"`, because leaving a **Match** is an **Action** Claude must choose.
3. In-**Match** Plans fail `wrong_screen` with `expected` and `actual`, and so does `observe` for the in-**Match** lenses (`match`, `board`, `tower`, `placement`, `map`, `hero`) outside `in_match`, victory and defeat, with `suggest: "start_match"`. A Plan that sees the **Screen** move mid-run (a defeat during `place_tower`) fails the same way.

TS NextStep turns this into a sentence: "You are on the main menu. Call start_match or continue_save first."

### 2.6 Versioning

- Major in the path and header. Within v1, changes are additive only: new Plans, lenses, optional args, result fields, error codes. TS parses envelopes with loose zod objects and treats an unknown code like `internal`, showing the message.
- `hello.plans` is the Plan capability list; `hello.capabilities` is the game-build capability list from Probe. One TS release works with an older mod (`unsupported_by_mod`) and with a half-broken game build (`unsupported`).
- `hello.session` changes on every mod start. TS drops its cache, and old tickets answer `cancelled{mod_restarted}`.
- `hello.game` vs `worksOn` lets `get_status` warn "the mod targets 58.2, the game is 59.0".
- A breaking change ships as `/v2/` beside `/v1/` for one mod release.

## 3. MCP tool surface

`R` = `observe`, `P` = `run` with the Plan of the same name unless noted. Annotations: `ro` = `readOnlyHint: true`; `D` = `destructiveHint: true`; otherwise `readOnlyHint: false, destructiveHint: false`. All game tools are `openWorldHint: false` except `get_current_events`, `search_wiki` and `read_wiki`. Every tool's text is a **Turn Report** while in a **Match**.

### 3.1 Looking (any Screen; allowed in Flaggable Modes)

| Tool | Purpose | Key params | Ann. | Route |
|---|---|---|---|---|
| `get_status` | Where the game is: **Screen**, **Mode**, whether **Actions** are allowed, versions, degraded capabilities | — | ro | `hello` + R `screen` |
| `get_match` | **Cash**, **Lives**, **Round**, **Map**, **Difficulty**, **Mode**, speed, auto-start, every **Tower** | — | ro | R `match`, `board`, `hero` |
| `get_tower` | One **Tower** in detail: next price per **Upgrade Path** and why not, **Targeting** options, **Abilities**, **Hero Panel** controls | `tower` | ro | R `tower` (+ `hero`) |
| `list_tower_types` | Every **Tower Type** and **Hero**, locked ones flagged, cost at this **Difficulty** | `includeLocked = true` | ro | R `tower_types` |
| `check_placement` | Can this **Tower Type** stand here and at what cost; nearest valid spots if not | `towerType`, `at` | ro | P `check_placement` (Read; PlacementAdvisor) |
| `get_map` | **Placement Areas** and **Track** as **World Positions** | `simplify?` | ro | R `map` |
| `screenshot` | The game view with a **World Position** grid | `gridStep = 20`, `longEdge?` | ro | P `capture` (Read) → Vision |
| `get_profile` | **Monkey Money**, Knowledge Points, owned **Monkey Knowledge**, XP, **Unlocks**, the **Selected Hero**, owned **Powers** and **Insta Monkeys**, `accountFlagged` | `sections?` | ro | R `profile`, `inventory` |
| `get_current_events` | Current races, bosses, CT, Odyssey and daily challenges | `kinds?` | ro, openWorld | Node only: OpenData |
| `search_wiki` | **Bloons Wiki** page titles and URLs for a query, credited (CC BY-SA 3.0) and marked as community-written data. The wiki's top 20 hits are reordered for BTD6, then cut to `limit`: the exact title's `(BTD6)` page, the exact title, other `(BTD6)` pages, untagged pages, then pages tagged for another game, abbreviated or spelled out (`(BCS)`, `(BTDB2)`, `(Bloons Pop!)`, `(Bloons TD Battles)`, ...) | `query`, `limit = 5` (1-10) | ro, openWorld | Node only: Wiki |
| `read_wiki` | A **Bloons Wiki** page's lead and numbered sections, or one section (by number or heading) as plain text, capped at 12,000 characters with the sections to read next | `page`, `section?` | ro, openWorld | Node only: Wiki |

Wiki answers, decided while building them: section numbers are MediaWiki's flat `index` (1, 2, 3 in page order), not dotted numbers like 2.1, and `section` starts at 1 (the lead comes with the outline). A heading used twice reads the first match and names the others by number. The 12,000-character cap covers a whole outline answer: the lead is cut first, and a long section list is trimmed with a note. Every answer that carries wiki text names the page URL and ends with the credit and data notice; error answers carry no wiki text, so they have neither (a missing section still puts the page URL in `structuredContent`). The notice says "outdated for the game version being played", not "58.2": the wiki tools work without the game running, so the server does not know the version there, and `get_status` names it.

### 3.2 Playing (in a Match)

| Tool | Purpose | Key params | Ann. | Route |
|---|---|---|---|---|
| `place_tower` | Place a **Tower** (or the selected **Hero**) at a **World Position** | `towerType`, `at` | — | P |
| `upgrade_tower` | Upgrade to target **Tiers** or to **Paragon**, buying each step; stops at the first refusal and reports the **Tiers** reached | `tower`, `to: "0-0-2" \| "paragon"` | — | P |
| `sell_tower` | Sell; reports the refund | `tower` | D | P |
| `set_targeting` | Change **Targeting**, or set a target point (Mortar, Dartling, ...) | `tower`, `targeting?`, `at?` | — | P |
| `use_ability` | Activate an **Ability**, with its **Ability Target** when it needs one: `onTower` for a **Tower** (an Engineer lists itself in `validTargets`; not yet confirmed live that the game accepts it), `at` for a position (Darkshift), both for a **Tower** then a position (Redeploy). Reports the **Tower** (`onTower`) and point (`at`) the game read back; `readBack: false` when the mod could not read the game's record of the target, which is then as asked, not confirmed. An unsupported Ability's error has `details.capability` (`prim.PrimeAbility.<InputClass>`, or `prim.PrimeAbility.other`) and `details.unproven: true` when the class is built but has not run live, so nothing is broken. Built but not yet proven live: position, Door Gunner and Redeploy (`unsupported` until research 07 records a pass of `conformance:live targets`); Ambush Tech and Carpet Bomb's points are not **Ability Targets** and stay unsupported by name | `tower`, `ability?`, `onTower?`, `at?` | — | P |
| `use_hero_panel` | Any **Hero Panel** control `get_tower` lists: a Geraldo shop item, a Corvus spell, a Rosalia mode, a stance toggle | `control`, `item?`, `at?`, `onTower?` | — | P `hero_panel` |
| `use_power` | Use an owned **Power** through the game's own **Power** button and click, by its input class (`instant`: no position; `track`: `at` on the **Track**; `placement`: `at` where a **Tower** could stand). One capability per class, `prim.PrimePower.<class>`; all three ran live on 58.2 (research 07), and `other` (an unmapped **Power**) is always degraded (research 10). Reports what the game did: `input`, `used`, `consumed` (0 when the game left it on the **Profile**), `remaining`, the placed **Tower** and point read back, `readBack: false` for a point it could not read back. A refusal uses nothing and closes the mode | `power`, `at?` | D (the game may take a **Profile** item) | P |
| `place_insta_monkey` | Place an owned **Insta Monkey** | `towerType`, `tiers`, `at` | D (consumes a **Profile** item) | P `place_insta` |
| `play_round` | **The default turn boundary**: start the next **Round**, wait for it to end, return the Round Report (lives lost, cash earned, **Hero Level**, ready **Abilities**, affordable upgrades, or victory or defeat) | `fastForward?`, `timeoutSec = 600` | — | P |
| `start_round` | Start without waiting | — | — | P |
| `wait_for` | Block until the **Round** ends, the **Match** ends, or **Round** n starts | `until: "round_end" \| "match_end" \| "round"`, `round?`, `timeoutSec ≤ 900` | ro | P `await` (Wait) |
| `set_speed` | Fast forward and auto-start | `fastForward?`, `autoStart?` | — | P |

### 3.3 Menus, Match flow and Purchases

| Tool | Purpose | Key params | Ann. | Route |
|---|---|---|---|---|
| `start_match` | From the title screen or any menu **Screen**: choose the **Hero**, then **Map**, **Difficulty**, **Mode**, and start | `map`, `difficulty`, `mode = "Standard"`, `hero?`, `onSave: "refuse" \| "overwrite" = "refuse"` | — | P |
| `continue_save` | Continue the saved **Match** on a **Map** | `map` | — | P |
| `choose_hero` | Set the **Hero** for new **Matches** on the hero screen, confirmed by the **Profile**'s **Selected Hero** | `hero`, `skin?` | — | P |
| `restart_match` | Restart (a new **Match**) | — | D | P `restart` |
| `quit_to_menu` | Leave the **Match** for the main menu | — | D | P `quit` |
| `enter_freeplay` | Continue into **Freeplay** from the victory **Screen** | — | — | P `freeplay` |
| `continue_after_defeat` | The defeat **Screen**'s **Monkey Money** continue: a **Purchase**, two phases | `confirm`, `quoteId?` | D | P `defeat_continue` (Purchase) |
| `purchase` | Monkey Knowledge, a **Hero**, an upgrade or **Tower Type** unlock with XP, a **Power** or **Insta Monkey** pack, through the game's own buy flow. First call quotes, second commits | `item: {kind, id, quantity?}`, `confirm` (required), `quoteId?` | D; `requiresUserInteraction` when the setting is on | P `purchase` (Purchase) |
| `dismiss_popup` | Press a named button on a popup an error reported. An **Account Decision** (the Modded Client popup) needs `userDecision: true`, set only after the user chose the button. A full-screen page a player clicks through (the **Profile** level-up's Monkey Knowledge page) is reported with the button Continue, answered by the page's own click handler; a popup showing no button the mod can press is refused unpressed | `button`, `userDecision?` | — | P `press_popup` |
| `ui_inspect` *(only with `BTD6_MCP_DEBUG=1`)* | List the buttons on the current **Screen**, to pin research §4 Q18-21 | `path?` | ro | R `ui` |

That is 32 tools (33 with the debug one). Names group by verb (`get_*`, `place_*`, `use_*`) so the list scans quickly. "Loadout" in the v1 scope is treated as the **Hero** choice (plus skin) until research 04 §3.4 defines it.

## 4. Usage examples

Numbers are illustrative, not game data.

### (a) CHIMPS game, a Dart Monkey to 0-0-2, one Round

```
Claude → start_match {map: "Monkey Meadow", difficulty: "Hard", mode: "CHIMPS"}
  TS  → POST /v1/run {plan: "start_match", args: {...}, waitMs: 25000}
  mod   Dispatcher job: screen main_menu ⊆ RequiredScreens; kind Action, not flaggable → Plan coroutine:
        NameResolver "Monkey Meadow" → MonkeyMeadow; Observe(names) confirms the save is absent;
        Actuate(LoadMatch) through GatedWorld → Progress{stage:"loading"} → Frames until screen in_match && settled
      ← {ok:true, pending:{ticket:"t3", progress:{stage:"loading"}}, screen:{id:"loading"}}
  TS  → POST /v1/await {ticket:"t3", waitMs:25000}
      ← {ok:true, result:{started:true}, screen:{id:"in_match"}, board:{cash:650, lives:1, round:6, towers:[]}}
Claude ← "Match m-7f3a: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 next. Cash 650, Lives 1. No Towers."
Claude → screenshot {}                      (capture Plan: JPEG + samples; AffineFit; Vision draws the grid)
Claude → place_tower {towerType: "dart", at: {x: -40, y: 20}}
  mod   NameResolver → DartMonkey; Observe(placement) ok → Actuate(Place) → Frames until receipt accepted(7)
      ← {ok:true, result:{towerId:7, cost:255}, board:{cash:395, ...}}
Claude ← "Placed Dart Monkey #7 at (-40, 20) for 255. Cash 395. Next: top 140, mid 115, bottom 85."
Claude → upgrade_tower {tower: 7, to: "0-0-2"}
  mod   UpgradePlanner 0-0-0 → 0-0-2 = [bottom, bottom]; for each: Observe(tower 7) price and allowed
        → Actuate(Upgrade 7, bottom) → await receipt
      ← {ok:true, result:{tiers:"0-0-2", spent:315}, board:{cash:80, ...}}
        (if Cash ran out at step 2: rejected_by_game{reason:"cannot_afford", reachedTiers:"0-0-1", price:230, have:110})
Claude → play_round {}
  mod   sinceSeq = 1042; Actuate(StartRound); Frames, every 30 checks Journal.Since(1042) for RoundEnded(6)|Victory|Defeat
      ← pending → progress "Round 6 running, 0 lives lost" → {ok:true, result:{round:6, ended:"round_end", livesLost:0}}
Claude ← "Round 6 done. Lives 1 (lost 0). Cash 80 → 312. Round 7 next. Affordable: #7 top 140, mid 115."
```

Five game calls and a screenshot, none of them a separate state read. Placement on the **Track** would have returned `rejected_by_game{reason:"invalid_placement", nearest:[{x:-40,y:28}, ...]}` and the hint "Retry place_tower at one of these".

### (b) Buy a Monkey Knowledge item

```
Claude → purchase {item: {kind: "monkey_knowledge", id: "More Cash"}, confirm: false}
  mod   kind Purchase, not flaggable. ScreenRoutes main_menu → [Open KnowledgeMainUI]; settle;
        select the item through the tree's own click (UiPaths); Observe(ui, profile): price 1 KP, button interactable
        → PurchaseDesk.Issue → Fail(confirmation_required)
      ← {ok:false, error:{code:"confirmation_required", details:{quote:{quoteId:"q7", item:"MoreCash",
          price:1, currency:"KnowledgePoints", balance:4, balanceAfter:3, expiresInSec:120}}}, screen:{id:"monkey_knowledge"}}
Claude ← "Monkey Knowledge 'More Cash' costs 1 Knowledge Point (you have 4, after: 3). Nothing bought.
          Call purchase again with confirm: true, quoteId: q7 within 120 s."
(Claude tells the user the price and asks; the user agrees.)
Claude → purchase {item: {...}, confirm: true, quoteId: "q7"}
  mod   select again → read the shown price → PurchaseDesk.Redeem(q7, 1) = Proceed
        → Actuate(PressButton buy) → OK on the game's own popup only if its text names the item
        → Frames until profile shows MoreCash owned and KP 3, or 120 frames pass
      ← {ok:true, result:{item:"MoreCash", spent:1, balanceBefore:4, balanceAfter:3, owned:true}}
```

If the shown price moved, the reply is `price_changed` with a fresh quote and nothing is pressed. `confirm: true` without a live `quoteId` is `confirmation_required`, never a blind buy, so a client that skips TS still cannot spend in one call. From inside a **Match** the first call returns `wrong_screen{suggest:"quit_to_menu"}`.

### (c) An Action attempted in a race

```
Claude → get_status {}         ← "In a Match: race 'Bloon Sprint'. Actions are NOT allowed (Flaggable Mode). Reads work."
Claude → place_tower {towerType: "Ninja Monkey", at: {x: 10, y: -30}}
  mod   Dispatcher job: Observe(screen).mode.canGetFlagged = true; ActionGate.Decide(Action) = Refuse.
        The Plan never starts; nothing reaches GameWorld.Actuate.
      ← {ok:false, error:{code:"refused_flaggable_mode", details:{mode:"Race", readsAllowed:true}},
         screen:{id:"in_match", mode:{flaggable:true}}, board:{round:14, lives:87, cash:2310, ...}}
Claude ← isError: "Refused: this is a race, a Flaggable Mode. Ninja Kiwi flags accounts that use a modded
          client here, so btd6-mcp only reads. Board: round 14, lives 87, cash 2,310. get_match and screenshot still work."
```

## 5. Test strategy per seam

The shared contract lives in `protocol/` at the repo root:
- `schema/*.json`: JSON Schema for every Plan's args, generated from the zod schemas (`z.toJSONSchema`); CI fails on drift.
- `scenarios/*.yaml`: an initial world (**Screen**, **Cash**, **Towers**, prices, flaggable or not, scripted refusals and late callbacks), a list of tool calls, and the expected outcomes. Hand-made, no game data (ADR 0006).
- `cassettes/*.jsonl`: request and response pairs recorded by the C# tests from the scenarios, each tagged with its protocol minor.

| Seam | Adapter in test | What is asserted | Tool |
|---|---|---|---|
| **Core through `Dispatcher.Handle`** (the main surface) | `GatedWorld(FakeWorld)`, `ManualFrames` | Every scenario. The gate as a property: for every Plan of kind Action or Purchase in `PlanCatalog`, run in a Flaggable FakeWorld, zero action primitives are actuated, and every Read and Wait succeeds (new Plans are covered automatically). Required-Screen checks from every **Screen**; `not_settled` while transitioning; `unexpected_popup`. Placement accepted, refused for **Cash** or terrain, callback 3 frames late, timeout at frame 31, `pending` past `waitMs` and collected by `await`. `upgrade_tower` stopping at a refused step with `reachedTiers`. Prime/Commit consuming exactly one owned item. Purchases: no confirm → quote and no `PressButton`; confirm without quote; `price_changed`; expiry; single use. Waits: an event appended between `StartRound` and registration is still seen; Victory or Defeat ends a wait; restart cancels. Slots: a second Action gets `busy`, a Read interleaves. A degraded capability → `unsupported` for exactly the Plans that need it. A step that throws → `game_exception`, and the next Plan runs | xUnit |
| Internal seams (UpgradePlanner, ScreenRoutes, PlacementAdvisor, NameResolver, AffineFit) | none | Direct table tests only where a table is clearer than a scenario: name folding, fit recovery on synthetic transforms with a 5 % outlier and a flip, "never leave a **Match** implicitly" over every route. Delete any that duplicate a scenario (replace, don't layer) | xUnit |
| **Endpoint** ↔ sockets | real loopback port, temp `connection.json`; parameterised over both `IListener` adapters | 401, 400, 404, 426; token file created on first run and reused; 20 parallel calls drained by a test pump thread standing in for `OnUpdate`; a 25 s long-poll cut short. This suite records the cassettes; CI fails if they change without a protocol minor bump | xUnit |
| **Runner, ToolCatalog, Narrator, NextStep** ↔ Bridge | `FakeBridge` replaying cassettes; scripted envelopes for `mod_restarted`, `unsupported_by_mod`, 401 then a good token, a ticket past `timeoutSec` | `@modelcontextprotocol/client` connected in memory to the real server: examples (a)-(c) end to end with the exact Turn Report text and `structuredContent`; tool-list snapshot (names, schemas, annotations, `requiresUserInteraction` only with the setting on); progress forwarding; MCP cancel → `cancel`. Narrator diff and NextStep hint tables (the most important TS tests, because a wrong Turn Report misleads on every turn) | Vitest, fake timers |
| **HttpBridge** ↔ mod | `Btd6Mcp.FakeHost` (real Core and Endpoint over FakeWorld), started by a CI job with the .NET SDK | Connection discovery from a temp game dir, env precedence, token, keep-alive, ticket loop, `mod_not_running` when the host is down, `protocol_mismatch`. Then every scenario through the real HTTP stack on both sides | Vitest (CI job) |
| **Vision** | real sharp | `GridOverlay` SVG snapshots for hand-made fits; one composite of a generated 64×64 JPEG with a sampled grid pixel; resize corrects the fit; large residual → legend warning | Vitest |
| **Wiki** | `FixtureWiki`; `BloonsWiki` over an injected fetch serving JSON shaped like real `formatversion=2` answers, invented content | Search and parse requests, redirects, template sections skipped, 1-hour cache, `missingtitle`, `invalidtitle` and network failure as errors whose next tool comes from NextStep, the bounded cache, wikitext to plain text, the 12,000-character cap. Through the in-memory MCP client (seam 3) | Vitest |
| **OpenData** | `FixtureOpenData`; `NkOpenData` against a local `node:http` fixture server | Normalisation, TTL, partial failure → `stale`. A live check only with `BTD6_LIVE=1`, never in CI | Vitest |
| stdio | `dist/index.js` spawned | Nothing but JSON-RPC on stdout | Vitest |
| **GameWorld** ↔ BTD6 | the real game | Not automatable. (1) CI compiles it against stubs; (2) CI greps it for the banned calls of research §5; (3) `hello.capabilities` from Probe after every game update; (4) **live conformance**: `npm run conformance -- --live` runs the scenarios tagged `live` (place, upgrade, sell, round, wait, menu, quote half of a Purchase, read half of a race) through HttpBridge against a running game on a throwaway profile, with the same assertions FakeWorld passes. When the game disagrees, fix the scenario, then FakeWorld | manual, before each release and after each game update |

## 6. Trade-offs

**Where leverage is high**
- **`IGameWorld` with two verbs plus Plans in Core.** About 12 lenses and 20 primitives carry 30 tools. Callback timing, menu settling, price re-checks and exactly-once consumption, the riskiest logic, are tested in milliseconds over thousands of FakeWorld frames. A rename after a game update is a fix in one `GameWorld` file (locality).
- **Dispatcher and Runner.** Every Plan gets screen checks, the gate, deadlines, tickets, board attachment and error mapping by being registered. Every tool gets validation, long-polling, progress, cancel, Turn Reports and next-step hints from one generic handler.
- **The gate twice over.** By Plan kind in the Dispatcher for clean refusals, and in `GatedWorld` before every action primitive, so no Plan can reopen the hole. Cheats have no primitive.
- **Board on every envelope + Narrator.** Removes the read after every **Action**, the most repeated call in a turn-by-turn game, and reports changes Claude did not cause.
- **`play_round`, `upgrade_tower(to:)`, `start_match`.** The three commonest multi-call sequences each become one call.
- **One contract, four uses.** Scenarios and cassettes drive xUnit, Vitest, the FakeHost end-to-end job and the live conformance run.

**Where it is thin, or costs something**
- **FakeWorld is a second, simplified BTD6** and can be wrong about the game (synchronous callbacks, popups, prices). Tests pass on its beliefs until live conformance or a research §4 answer corrects it.
- **GameWorld is wide in data.** Twelve lens projections are mechanical IL2CPP code with no automated tests, and most #1159-class crashes will happen there. Lenses are computed only on request, and Wait Plans observe at most every 30 frames.
- **`PressButton(uiPath)` and UiPaths** are weakly typed. Purchases and some **Hero Panel** controls break when the layout changes; Plans fail closed with `ui_changed`, and only live conformance finds it.
- **30 tools cost tokens** (an estimated 5-7k for descriptions and schemas) and give more names to choose from. Grouped names, "Use when" first lines and `get_status` answering "what can I do here" are the mitigation.
- **DTOs are written twice** (C# records, zod). Generated JSON Schema and cassettes catch shape drift, not a field one side ignores.
- **One exclusive Slot** means one acting agent per game. That is right for v1.
- **Not atomic.** `upgrade_tower` to 0-0-2 that fails at step 2 has spent the first step's **Cash**. The game has no rollback; results always report what was reached.

## 7. Why this over the alternatives

| Idea | From | Why it is in |
|---|---|---|
| Two-verb `IGameWorld` (`Observe` lenses, `Actuate` closed primitives), Plans as pure iterators in Core, `GatedWorld` decorator, cheats unrepresentable | alt-4 | Best locality for game updates and the deepest testable core; ADR 0004 enforced by type |
| Five endpoints with tickets and ≤ 25 s long-polls, `hello.session`, `unexpected_popup`, `dismiss_popup`, cassettes recorded by C# and replayed by TS | alt-4 | Generic, rarely changing protocol; drift fails CI |
| Intent-named tools, `play_round`, board on every in-Match envelope, Narrator Turn Reports, NextStep hints, NameResolver, PlacementAdvisor `nearest`, `sinceSeq` waits | alt-3 | Easiest for Claude to use correctly in the common case: one obvious tool per player act, no follow-up reads, errors that say what to call next |
| Single generic Runner/Dispatcher on each side | alt-3 (Dispatcher, ToolRunner), alt-4 (Runner) | One handler per side earns the cross-cutting behaviour once |
| Probes and degraded capabilities in `hello`, tools reporting `unsupported` with a reason | alt-2 | A renamed `CorvusManager` loses the spellbook, not the mod |
| Gate keyed on the Plan's kind (effect class), so new Plans are gated with no extra code; generic **Hero Panel** controls as a list | alt-2 | Locality for the safety rule; new Heroes with ordinary buttons need no new tool |
| Every Plan is one coroutine started inside a job through `IFrameHost` (`MelonFrameHost` / `ManualFrames`) | alt-1, alt-3 | ADR 0003 taken literally, with one port instead of alt-4's pump-plus-coroutine split |
| `FakeHost` end-to-end job, shared scenario files run live with `npm run conformance -- --live`, schema generated from zod | alt-1 | Both sides run real code in CI; FakeWorld is checked against the game with the same assertions |
| HTTP status only for transport; game outcomes in a `200` envelope | alt-1, alt-3 | One parser in TS; refusals still carry `screen` and `board` |

Rejected:
- alt-1's Plan grammar exposed to Claude (`act` with eleven Step kinds and labels). It is deep for the protocol, but it moves complexity into a schema Claude must compose, and the unit of failure becomes a Step index. We keep Plans, but only inside the mod.
- alt-2's path-and-affordance graph and its generic `btd6_do`. It is flexible, but it is stringly typed across the seam, it needs two tool tiers, the manifest changes under Claude, and its extension API, `/events` and `/batch` are bets on clients v1 does not have.
- alt-3's ~35-method `IGame`. It is as wide as the tool surface, so every feature added IL2CPP code. Its per-hero tools (`geraldo_*`, `corvus_*`) are folded into `use_hero_panel`.
- alt-4's `Raster`, `Clock`, `ISecretStore` and `ConnectionSource` ports. Each had only a hypothetical second adapter: real sharp, fake timers and temp directories test them directly.
