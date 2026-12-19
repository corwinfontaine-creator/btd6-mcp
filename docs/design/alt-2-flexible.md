# Alternative design 2: the game as a self-describing affordance graph

Design constraint: **maximise flexibility**. Support many use cases and extension: future game updates, new **Heroes**, new **Modes**, and clients other than MCP.

The obvious design gives every operation its own endpoint (`POST /tower/place`, `POST /tower/upgrade` ...) and its own MCP tool, so a new **Hero Panel** means a new C# handler, a new route, a new DTO, a new zod schema and a new tool. This design goes the other way.

> The mod does not expose operations. It exposes a **graph of nodes**. Each node is something the player can see (the **Match**, a **Tower**, a **Tower Type**, Geraldo's shop, the **Profile**, the current screen) and has **properties** (what can be read) and **affordances** (what can be done to it right now, with arguments, a price and a reason when it is unavailable). The protocol has six verbs that work on any node. Everything specific to BTD6 lives in small **providers** that plug in at one seam.

Protocol vocabulary in this document (these are not domain terms and never appear in tool text shown to Claude):

- **node**: an addressable thing, named by a path such as `/match/towers/17`.
- **kind**: the type of a node (`tower`, `tower-type`, `hero-panel.geraldo-shop`, `screen.main-menu`).
- **affordance**: a named thing that can be done to a node, declared with an **effect** class: `read`, `query`, `action` (a glossary **Action**) or `purchase` (a glossary **Purchase**).
- **operation**: one running invocation of an affordance, which may span many frames.
- **provider**: the adapter code that implements one or more kinds against IL2CPP.

ADRs respected: 0001 (in-game mod), 0002 (HTTP + JSON on 127.0.0.1:7643 with a token, TS MCP server separate, waits are single requests with a timeout), 0003 (the HTTP thread only enqueues, jobs drain in `OnUpdate`, multi-frame work runs as coroutines started inside a job, objects are looked up again each frame), 0004 (**Player Path** only), 0005 (refuse only in **Flaggable Modes**), 0006 (no game data, everything live), 0007 (mod GPL-3.0, server MIT), 0008 (mod captures screenshots and returns an affine fit).

---

## 1. Module map

### 1.1 The mod (C#, net6.0): three assemblies, one seam

```
Btd6Mcp.Core      (no game references; xUnit-testable)   GPL-3.0
   ▲   the seam: IProvider + IOperation + IJournalWriter
Btd6Mcp.Game      (the only assembly that references Il2Cpp*, Mod Helper)
Btd6Mcp.FakeWorld (test adapter: in-memory providers + a standalone host exe)
```

The seam sits **at the node level, not the operation level**. Core never asks "place a tower". It asks a provider "what are the properties and affordances of `/tower-types/DartMonkey`?" and "begin affordance `place` with `{at:{x,y}}`". That is why one seam carries every feature in v1 and every future one.

#### What crosses the seam (all plain .NET, no IL2CPP type)

```csharp
interface IProvider {                       // one per kind family
  ProviderInfo Info { get; }                // kinds served, version, self-check status
  IEnumerable<KindSchema> Describe();       // property and affordance schemas, built from live GameModel
  NodeSnapshot? Read(NodePath path, FieldMask fields, IFrame frame);   // null = not present now
  IEnumerable<NodePath> Children(NodePath path, IFrame frame);
  IOperation Begin(NodePath path, string affordance, JsonObject args, IFrame frame);
  SelfCheck Probe(IFrame frame);            // do the IL2CPP members this provider needs still exist?
}
interface IOperation {                      // polled once per frame by Core on the main thread
  OpStatus Poll(IFrame frame);              // Pending | Done(JsonNode result) | Failed(GameRejection)
  void Cancel();
}
interface IFrame { long FrameNo; ScreenInfo Screen; ModeInfo Mode; }   // read once per frame by the adapter
interface IJournalWriter { void Append(GameEvent e); }                 // thread-safe, called from Mod Helper hooks
```

Inside an `IOperation` the game provider may start a coroutine (ADR 0003: started from inside a job, on the main thread). `Poll` only reports whether that coroutine has finished. The fake provider finishes after a scripted number of frames.

#### Core modules

| Module | Interface (what callers use) | What it hides | Dependencies (DEEPENING category) | Adapters |
|---|---|---|---|---|
| **Transport** | `Start(port, token)`, `Stop()` | HttpListener, the localhost and TcpListener fallbacks, token check, JSON (de)serialisation, HTTP status mapping, long-poll parking | HttpListener (2, local-substitutable: tests bind a random loopback port) | none needed |
| **Protocol** | `Task<Reply> Handle(Request)` | the six verbs, `/v1` and `/v2` coexistence, request validation against the manifest, batching | Scheduler, Graph (1) | none |
| **Scheduler** | `Task<T> Submit(Job, deadline)`, `Tick(budget)` called from `OnUpdate` | the `ConcurrentQueue`, frame budget, deadlines, atomic job state, polling of running operations, cancellation, `Busy` when loading | `IClock` (1) | real clock; manual clock in tests |
| **Graph** | `Read(paths, mask)`, `Children(path)`, `Begin(path, affordance, args)` | path parsing, routing a path to its provider, `NotAvailable` with the current screen when a node is absent, disabling a kind whose `Probe` failed | `IProvider` (port, 4: the game is a true external) | `Btd6Mcp.Game` providers; `FakeWorld` providers |
| **Gate** | `Decision Check(effect, ModeInfo, affordance)` | the ADR 0005 rule applied to the effect class, so every affordance, including ones added later, is gated with no extra code | none (1) | none |
| **Quotes** | `Quote Issue(path, affordance, args, price)`, `Verify(quoteId, currentPrice)` | the **Purchase** confirmation protocol: quote ids, expiry, binding the quote to path, args and price, `PriceChanged` | `IClock` (1) | none |
| **Journal** | `Append(e)`, `Since(seq)`, `WaitFor(Predicate, from, deadline)` | the ring buffer of game events, sequence numbers, the predicate language, the race between "already happened" and "will happen" | `IClock` (1) | none |
| **Navigator** | `Plan(from screen, to target) -> steps` | a shortest path over the screen graph that providers declare (edges such as `main-menu -> map-select` via affordance `play`), retries, and settling on transitions | Graph (1) | none |
| **Composites** | registers core-hosted affordances such as `upgradeTo`, `startMatch`, `goTo` | macro affordances built out of provider affordances, which stop at the first failure and report partial progress | Graph, Navigator (1) | none |
| **Manifest** | `Build() -> Manifest`, `ETag` | merging providers' `KindSchema`s with Composites and the effect and gate metadata; rebuilt when a provider's schema hash changes (a new **Unlock**, a Match start) | Graph (1) | none |
| **AffineFit** | `Fit(samples) -> {matrix, residualPx}` | least squares from World Position to pixel over sampled `GetWorldFromPointer` points | none (1) | none |
| **Errors** | `Reply From(Exception or GameRejection)` | the one mapping from failures to error codes (§2.4) | none (1) | none |
| **Extensions** | `Btd6McpApi.Register(IProvider)` (public static, for other mods) | late registration, kind name collisions, namespacing (`ext.<modId>.<kind>`) | Graph (1) | other MelonLoader mods; tests |

#### Game adapter modules (`Btd6Mcp.Game`), each an `IProvider`

| Provider | Kinds | Notes |
|---|---|---|
| `SessionProvider` | `session` | game and mod versions, `ModeInfo` (`CanGetFlagged()`, `IsAccountFlagged()`, Mode, Difficulty, event ids) |
| `ScreenProvider` | `screen.*` | current menu from `MenuManager`, popups, the screen graph edges, and `capture` (end-of-frame `ReadPixels`, JPEG, plus samples for AffineFit) |
| `MenuFlowProvider` | `screen.main-menu`, `screen.victory`, `screen.defeat`, ... | `loadMatch`, `continueSave`, `restart`, `quit`, `freeplay`, `continueAfterDefeat` (a `purchase` when it costs Monkey Money) |
| `MatchProvider` | `match`, `match.rounds` | Cash, Lives, Round, `startRound`, `fastForward`, `autoStart` |
| `TowerTypeProvider` | `tower-type` | every **Tower Type**, locked or unlocked, flagged; `canPlace` (query), `place` (action) |
| `TowerProvider` | `tower`, `tower.ability` | Tiers, `upgrade`, `upgradeParagon`, `sell`, `setTargeting`, `activate` |
| `HeroProvider` | `hero`, `hero-select` | **Hero Level**; hero and loadout choice on the menu side |
| `HeroPanelProvider` (one per family) | `hero-panel.geraldo-shop`, `hero-panel.corvus-spellbook`, `hero-panel.buttons` | `hero-panel.buttons` is generic: it reflects a Hero's own toggle buttons (Rosalia's modes, Quincy's stance, Zephyr's sense) as affordances, so a future **Hero** with ordinary panel buttons needs no new code |
| `PowerProvider`, `InstaProvider` | `power`, `insta` | owned counts; `use {at}` runs the game's prime-then-commit input mode as one operation |
| `ProfileProvider` | `profile`, `profile.knowledge`, ... | read-only (ADR 0004): Monkey Money, Knowledge Points, owned **Monkey Knowledge**, XP, **Unlocks**, owned **Powers** and **Insta Monkeys** |
| `StoreProvider` | `store.knowledge`, `store.hero`, `store.power`, `store.upgrade` | each item is a node whose `buy` affordance has effect `purchase`; it presses the game's own buy button |
| `EventTap` | (no kind) | Mod Helper hooks → `IJournalWriter` |
| `ModEntry` | (MelonMod) | builds Core, registers providers, calls `Scheduler.Tick` from `OnUpdate` |

Every provider is shallow on purpose. Its job is "translate one corner of IL2CPP into nodes". The depth lives in Core, which every provider borrows.

### 1.2 The TS server (Node, MIT)

| Module | Interface | What it hides | Dependencies (category) | Adapters |
|---|---|---|---|---|
| **Bridge** (port) | `hello()`, `manifest()`, `read()`, `invoke()`, `op()`, `wait()`, `events()` | HTTP, token header, retries on connection refused, long-poll loops for `running` operations | the mod (3, remote but owned) | `HttpBridge` (prod); `MemoryBridge` (tests, backed by a TS fake graph); `CassetteBridge` (replays recorded sessions, for regression and demos) |
| **Connection** | `resolve() -> {port, token}` | `BTD6_GAME_DIR`, default Steam path, env overrides, re-reading the file on each connect | filesystem (2: a temp directory in tests) | none |
| **Capabilities** | `has(kind, affordance)`, `schemaOf(...)`, `onChange(cb)` | manifest caching by ETag, the version handshake, the JSON Schema subset → zod conversion | Bridge (1 once injected) | none |
| **ToolCatalog** | a list of `ToolSpec` values (data, not code) | names, descriptions, zod input schemas and the mapping from tool to protocol call, all owned by TS | Capabilities (1) | none |
| **ToolCompiler** | `register(server, catalog, capabilities)` | turning `ToolSpec`s into `registerTool` calls, hiding tools whose affordances are missing or disabled, sending `tools/list_changed` when the manifest changes | MCP SDK (2: the SDK's in-memory client and server pair) | none |
| **Renderer** | `toContent(reply) -> CallToolResult` | the conversion from errors to readable text with next-step hints, `structuredContent`, compact node rendering | none (1) | none |
| **GridOverlay** | `draw(jpeg, affine, opts) -> png` | resizing, SVG grid in World Positions, labels | sharp (2: runs in CI) | none |
| **OpenData** | `currentEvents()` | Ninja Kiwi Open Data API, caching, schema drift | `fetch` (4, true external) | real fetch; fixture fetch |
| **Server** | `createServer(deps)` | wiring; `serveStdio` | everything above | none |

---

## 2. The bridge protocol

Plain HTTP + JSON on `http://127.0.0.1:7643`, header `Authorization: Bearer <token>`. All paths are under `/v1`. Six verbs:

| Verb | HTTP | Purpose |
|---|---|---|
| hello | `GET /v1/hello` | versions and handshake |
| manifest | `GET /v1/manifest` (ETag) | every kind, property, affordance, effect, argument schema, and the screen graph |
| read | `POST /v1/read` | snapshot one or more nodes, in one main-thread job |
| invoke | `POST /v1/invoke` | begin an affordance; returns `done`, `running`, or `quote` |
| op | `GET /v1/ops/{opId}?waitMs=` | long-poll a running operation |
| wait | `POST /v1/wait` | long-poll until a predicate over events and state holds |

Also `GET /v1/events?after=<seq>&waitMs=` (tail the Journal; for dashboards, recorders and other clients) and `POST /v1/batch` (a list of reads and invokes run in order in one job, stopping at the first failure).

### 2.1 Handshake and versioning

```json
GET /v1/hello
{ "protocol": "1.0", "accepts": ["1.0"],
  "mod": "0.1.0", "game": "58.2", "modHelper": "3.6.15",
  "manifestEtag": "a91f", "journalSeq": 4412,
  "providers": [ {"name":"TowerProvider","version":3,"status":"ok"},
                 {"name":"HeroPanelProvider.corvus","version":1,"status":"degraded",
                  "reason":"CorvusManager.CastSpell not found"} ] }
```

- **Protocol version** (`1.x`) covers the six verbs and the envelope. Minor versions only add fields. A breaking change gets `/v2/...` served next to `/v1` for one release.
- **Manifest content** is versioned by ETag, not by protocol: a new **Hero**, a new **Mode** id or a new affordance changes the manifest, not the protocol. Clients are written to tolerate kinds they do not know.
- **Provider version and status** let a game update break one kind instead of the whole mod. `Probe` runs at start and at each Match start. A failed probe marks the kind `degraded`, its affordances `available:false, reason:"AdapterBroken"`, and the TS server hides the tools that depend on it.

### 2.2 Nodes and paths

```
/session                         Mode, Difficulty, flaggable, versions
/screen                          the current screen (a kind screen.*), capture
/match                           Cash, Lives, Round; startRound, fastForward, autoStart
/match/towers/{towerId}          one Tower
/match/towers/{towerId}/abilities/{i}
/match/hero                      the Hero Tower, if placed
/match/hero/panel                a hero-panel.* kind, if the Hero has one
/tower-types/{id}                every Tower Type, locked and unlocked
/powers/{id}   /instas/{id}      owned counts; use
/profile  /profile/knowledge/{id}  /profile/unlocks  ...
/store/knowledge/{id}  /store/hero/{id}  /store/power/{id}
/screens/{name}                  screens reachable through the screen graph
```

A snapshot:

```json
{ "path": "/match/towers/3", "kind": "tower",
  "props": { "towerId": 3, "type": "DartMonkey", "tiers": "0-0-1",
             "at": {"x": -40, "y": 20}, "targeting": "First", "sellValue": 150 },
  "affordances": [
    {"name":"upgrade", "effect":"action", "args":{"path":"top"},
     "available":true, "price":{"currency":"Cash","amount":150}},
    {"name":"upgrade", "effect":"action", "args":{"path":"bottom"},
     "available":true, "price":{"currency":"Cash","amount":215}},
    {"name":"upgrade", "effect":"action", "args":{"path":"middle"},
     "available":false, "reason":"Locked: needs the Unlock of Dart Monkey middle tier 1"},
    {"name":"sell", "effect":"action", "available":true},
    {"name":"setTargeting", "effect":"action", "argsSchema":{"targeting":{"enum":["First","Last","Close","Strong"]}}}
  ] }
```

Enums such as targeting options, **Tower Type** ids, **Map**, **Difficulty** and **Mode** ids are filled from the live `GameModel` (ADR 0006). A `FieldMask` (`"fields": ["props.tiers","affordances"]`, `"depth": 1`) keeps reads cheap.

### 2.3 Invoking, long-running work and multi-frame actions

```json
POST /v1/invoke
{ "path": "/tower-types/DartMonkey", "affordance": "place",
  "args": {"at": {"x": -40, "y": 20}},
  "timeoutMs": 3000, "idempotencyKey": "c7e1" }
```

The reply is one of:

```json
{ "status": "done", "opId": "op-91", "result": {"towerId": 3, "path": "/match/towers/3"},
  "events": [{"seq": 4413, "type": "TowerPlaced", "towerId": 3}], "journalSeq": 4413 }

{ "status": "running", "opId": "op-92", "progress": {"step": "map-select", "of": 4} }

{ "status": "quote", "quote": {"id": "q-5", "price": {"currency":"KnowledgePoints","amount":1},
  "expiresInMs": 60000, "summary": "Monkey Knowledge: Fast Upgrades"} }
```

- **Multi-frame actions** (placement callback, menu transitions, prime-then-commit, screenshots) are `IOperation`s polled by the Scheduler. If one finishes within `timeoutMs` the reply is `done`. Otherwise it is `running` and the client long-polls `GET /v1/ops/{opId}?waitMs=25000`. One request is still one wait with a timeout (ADR 0002). The operation continues if the client goes away, and a later `op` call collects the result.
- **idempotencyKey**: a retried invoke with the same key returns the first operation instead of placing twice.
- **Waits** use the predicate language (evaluated in Core against the Journal and against fresh reads):

```json
POST /v1/wait
{ "from": 4413, "timeoutMs": 120000,
  "until": {"any": [ {"event": "RoundEnded", "where": {"round": 1}},
                     {"event": "Defeat"}, {"event": "Victory"} ]},
  "then": {"read": ["/match"]} }
```

Predicates: `event` (+ `where` on its fields), `prop` (`{"prop":"/match.cash", "gte": 2000}`, re-checked each frame), `screen` (`{"screen":"screen.victory"}`), `all`, `any`, `not`. `from` closes the race: an event that fired after the caller's last `journalSeq` but before the wait arrived still matches. On timeout the reply is `{ "matched": false, "journalSeq": ... }`, not an error.

### 2.4 Error model

Every failure is `{"error": {...}}` with one code from a closed list:

```json
{ "error": { "code": "NotAvailable", "message": "No Match is in progress.",
  "path": "/match/towers/3", "affordance": "upgrade",
  "screen": {"kind": "screen.main-menu"},
  "hint": [{"path": "/screen", "affordance": "goTo", "args": {"target": "match"}},
           {"path": "/screens/main-menu", "affordance": "continueSave"}],
  "retryable": false } }
```

| Code | HTTP | When |
|---|---|---|
| `Unauthorized` | 401 | bad or missing token |
| `ProtocolMismatch` | 426 | client protocol not in `accepts` |
| `UnknownNode` / `UnknownAffordance` | 404 | the path or name is not in the manifest |
| `NotAvailable` | 409 | **wrong screen**: the node exists in the manifest but not now; always carries `screen` and `hint` (Navigator routes) |
| `Busy` | 503 | loading, `IsTransitioning`, singletons null; `retryable:true`, `retryAfterMs` |
| `Refused` | 403 | the Gate: `reason:"FlaggableMode"`, `mode` |
| `InvalidArgs` | 422 | schema validation, with JSON pointers |
| `Rejected` | 422 | the game said no on the **Player Path**: `gameReason` such as `NotEnoughCash`, `InvalidPlacement`, `PathLocked`, `NotOwned` |
| `QuoteRequired` / `QuoteExpired` / `PriceChanged` | 428 / 410 / 409 | the Purchase protocol |
| `Timeout` | 504 | the operation exceeded its own hard deadline (not the long-poll window) |
| `AdapterBroken` | 501 | the provider's probe failed after a game update |
| `Internal` | 500 | anything else, with a log correlation id |

### 2.5 Gate and Purchase protocol (in Core, effect-driven)

- `read` and `query` effects always pass (reads are allowed everywhere, ADR 0005).
- `action` and `purchase` are refused when `ModeInfo.flaggable` is true. The Gate sees only the effect class, so no provider can forget it.
- `purchase`: an invoke without `confirm` returns a `quote` with the price the game shows, read through the provider. An invoke with `"confirm": true, "quoteId": "q-5"` commits. Core asks the provider for the price again on the main thread; if it differs, `PriceChanged` with the new quote. Quotes are bound to path, affordance, args and price, and expire after 60 s. There is no path from `invoke` to a commit without a quote id.

---

## 3. The MCP tool surface

Two tiers, both declared as `ToolSpec` data in TS. The TS server owns every name, description and zod schema; the manifest only supplies live enums and availability.

### 3.1 Tier 1: six generic verbs (always registered)

| Tool | Purpose | Key params | Maps to |
|---|---|---|---|
| `btd6_look` | read nodes and what can be done to them | `paths[]`, `fields?`, `depth?` | `read` |
| `btd6_do` | do any affordance on any node | `path`, `affordance`, `args`, `confirm?`, `quoteId?` | `invoke` (+ `op` long-poll) |
| `btd6_wait` | wait for events or a state condition | `until` (predicate), `timeoutSec` | `wait` |
| `btd6_screenshot` | see the screen with a World Position grid | `gridStep?`, `maxEdge?` | `invoke /screen capture` + GridOverlay |
| `btd6_describe` | which kinds and affordances exist, with schemas | `kind?` | `manifest` |
| `btd6_events` | current Ninja Kiwi events | `kinds?` | OpenData (Node only) |

These six reach every v1 feature and every future one with no TS release: a new **Hero Panel** shows up in `btd6_look /match/hero/panel` the day the provider ships.

### 3.2 Tier 2: curated tools (sugar, hidden when unsupported)

Each one is a `ToolSpec { name, description, input: zod, call: (args) => ProtocolCall, annotations }`. They exist because named tools with good descriptions are easier for Claude to find, not because the protocol needs them.

| Tool | Purpose | Key params | Maps to |
|---|---|---|---|
| `get_match` | Cash, Lives, Round, Towers, Hero | `include?` | `read /match` depth 2 |
| `list_tower_types` | Tower Types, locked flagged, prices at this Difficulty | `unlockedOnly?` | `read /tower-types` |
| `check_placement` | can this Tower Type stand here, and its cost | `type`, `at` | `invoke canPlace` (query) |
| `place_tower` | place a Tower | `type`, `at` | `invoke /tower-types/{type} place` |
| `upgrade_tower` | upgrade to target Tiers, or one Upgrade Path | `towerId`, `to` ("0-0-2") or `path` | `invoke upgradeTo` (composite) or `upgrade` |
| `make_paragon` | Paragon upgrade | `towerId` | `invoke upgradeParagon` |
| `sell_tower`, `set_targeting`, `use_ability` | | `towerId`, ... | `invoke` on the tower node |
| `hero_panel` | read or act on the Hero Panel | `affordance?`, `args?` | `read`/`invoke /match/hero/panel` |
| `use_power`, `place_insta` | prime-then-commit at a World Position | `id`, `at` | `invoke use` |
| `start_round`, `set_speed` | start the Round; fast forward and auto-start | `fastForward?`, `autoStart?` | `invoke /match ...` |
| `wait_round_end` | until the Round ends, Victory or Defeat | `timeoutSec` | `wait` with the predicate in §2.3 |
| `start_match` | from any screen: Map, Difficulty, Mode, Hero, loadout | `map`, `difficulty`, `mode`, `hero?` | `invoke /screen startMatch` (composite: Navigator + `loadMatch`) |
| `game_flow` | continue save, restart, quit, freeplay, continue after Defeat | `step` | `invoke` on the current screen |
| `get_profile` | read-only Profile | `sections?` | `read /profile` |
| `purchase` | buy through the game's own flow | `item` (store path), `confirm?`, `quoteId?` | `invoke buy` (quote, then commit); `destructiveHint: true` |

The ToolCompiler drops a curated tool if `Capabilities.has()` is false for its affordance, and re-registers on manifest change (`tools/list_changed`). Descriptions say when a tool exists only on some screens.

---

## 4. Usage examples

### (a) CHIMPS on a Map, a Dart Monkey to 0-0-2, one Round

```
Claude → start_match {map:"MonkeyMeadow", difficulty:"Hard", mode:"Clicks"}
   TS  → POST /v1/invoke {path:"/screen", affordance:"startMatch",
                          args:{map:"MonkeyMeadow",difficulty:"Hard",mode:"Clicks"}, timeoutMs:3000}
   mod : Gate(action, not flaggable) ok → Composite startMatch:
         Navigator plans current screen → main-menu (settled) → MenuFlowProvider.loadMatch
         (InGameData + UI.LoadGame, a coroutine inside the job)
       ← {status:"running", opId:"op-7", progress:{step:"loading"}}
   TS  → GET /v1/ops/op-7?waitMs=25000
       ← {status:"done", result:{match:"/match", round:6}}     (CHIMPS starts at Round 6)
Claude → btd6_screenshot {}            (JPEG + affine from the mod, grid drawn in Node)
Claude → check_placement {type:"DartMonkey", at:{x:-40,y:20}}
       ← {placeable:true, price:{currency:"Cash",amount:200}}
Claude → place_tower {type:"DartMonkey", at:{x:-40,y:20}}
       ← {towerId:3, path:"/match/towers/3", events:[TowerPlaced]}
Claude → upgrade_tower {towerId:3, to:"0-0-2"}
   TS  → invoke /match/towers/3 upgradeTo {tiers:"0-0-2"}
   mod : Composite: upgrade bottom, wait for callback, upgrade bottom again
       ← {status:"done", result:{tiers:"0-0-2", spent:{Cash:...}}}
          (if Cash ran out: Rejected NotEnoughCash, details.progress:{tiers:"0-0-1"})
Claude → start_round {}
       ← {status:"done", journalSeq:5120}
Claude → wait_round_end {timeoutSec:180}
   TS  → POST /v1/wait {from:5120, until:{any:[{event:"RoundEnded"},{event:"Defeat"},{event:"Victory"}]},
                        then:{read:["/match"]}}  (repeated by TS when 120 s passes with matched:false)
       ← {matched:true, event:{type:"RoundEnded",round:6}, reads:{"/match":{cash:..., lives:...}}}
```

### (b) Buying a Monkey Knowledge item

```
Claude → get_profile {sections:["knowledge"]}
       ← {knowledgePoints:3, owned:[...], available:["FastUpgrades", ...]}
Claude → purchase {item:"/store/knowledge/FastUpgrades"}
   TS  → invoke {path:"/store/knowledge/FastUpgrades", affordance:"buy"}
   mod : Graph: node needs screen.monkey-knowledge → Navigator would route, but
         purchases never navigate implicitly: NotAvailable + hint goTo
       ← 409 {code:"NotAvailable", screen:{kind:"screen.main-menu"},
              hint:[{path:"/screen",affordance:"goTo",args:{target:"monkey-knowledge"}}]}
Claude → btd6_do {path:"/screen", affordance:"goTo", args:{target:"monkey-knowledge"}}   → done
Claude → purchase {item:"/store/knowledge/FastUpgrades"}
       ← {status:"quote", quote:{id:"q-5", price:{currency:"KnowledgePoints",amount:1},
          summary:"Monkey Knowledge: Fast Upgrades", expiresInMs:60000}}
Claude tells the user the price and asks.
Claude → purchase {item:"/store/knowledge/FastUpgrades", confirm:true, quoteId:"q-5"}
   mod : Quotes.Verify (price re-read on the main thread) → StoreProvider presses the game's buy button
       ← {status:"done", result:{owned:true}, events:[{type:"ProfileChanged",section:"knowledge"}]}
```

### (c) An Action attempted in a race

```
Claude → get_match {}                        → works (reads are allowed)
Claude → place_tower {type:"DartMonkey", at:{x:0,y:0}}
   mod : Gate.Check(effect:"action", ModeInfo{flaggable:true, mode:"Race"}) → Refused
       ← 403 {code:"Refused", reason:"FlaggableMode", mode:{event:"race"},
              message:"Actions are refused in races, public co-op and Odyssey: Ninja Kiwi flags modded clients there. Reads still work."}
   TS  : Renderer returns isError:true with that text; no retry hint.
```

`/session` reports `flaggable:true` up front, so a client can also check before trying.

---

## 5. Test strategy at each seam

| Seam | Test surface | Adapter in tests | What is asserted |
|---|---|---|---|
| **IProvider** (Core ↔ game) | Core's `Protocol.Handle` | `FakeWorld` providers: an in-memory Match, Towers, a screen graph, a scripted Geraldo shop, a Profile, all built from small hand-made fixtures (ADR 0006) | routing, `NotAvailable` with hints, Gate per effect class, quote issue and verify and expiry and `PriceChanged`, idempotency, long-poll `running → done`, operation timeouts, `Busy` during a fake loading screen, a degraded provider disabling its kind, Composites stopping with partial progress, Navigator routes |
| **Scheduler / IClock** | `Submit`, `Tick` | manual clock and manual frame ticks | frame budget honoured, jobs never run off the "main thread" (the ticking thread id), deadlines, cancellation |
| **Journal predicates** | `WaitFor` | in-process | the from-seq race, `any`/`all`/`not`, `prop` re-checks, timeout returns `matched:false` |
| **AffineFit** | `Fit` | in-process | known matrices recovered, residual reported, degenerate samples rejected |
| **Transport** | real HTTP on a random loopback port | FakeWorld | token check, status mapping, long-poll parking, oversized bodies, keep-alive |
| **Provider conformance** | a shared xUnit suite `ProviderContract<T>` (snapshot shape, every declared affordance has a schema, Begin returns an operation that terminates, Probe reports honestly) | FakeWorld in CI; the real providers via `GET /v1/selftest` in a Sandbox Match, run by hand after each game update | the fake and the real providers behave alike at the seam |
| **Bridge** (TS ↔ mod) | TS modules through `Bridge` | `MemoryBridge` (TS fake graph) for unit tests; **golden protocol fixtures** (JSON request and reply pairs emitted by the C# Transport tests) replayed by `CassetteBridge`; an optional CI job runs `Btd6Mcp.FakeWorld.Host` (dotnet) and drives it with `HttpBridge` | tool → protocol mapping for every `ToolSpec`, Renderer output for every error code, curated tools hidden when the manifest lacks them, `tools/list_changed` on ETag change, the long-poll loop for `wait_round_end` |
| **MCP surface** | the SDK's in-memory client and server pair | MemoryBridge | tool listing, input validation, annotations (`destructiveHint` on `purchase`), structured content |
| **GridOverlay** | `draw` | real sharp | pixel checks on a synthetic image with a known affine |
| **OpenData** | `currentEvents` | fixture fetch | parsing, caching, an unavailable API degrades to a message |

The golden fixtures are the contract between the two languages: a protocol change that is not reflected on both sides fails CI on one of them.

---

## 6. Trade-offs

### Where leverage is high

- **The Gate and the Purchase protocol are keyed on the effect class**, so they cover every present and future affordance in one place. A new store item or **Hero Panel** button is gated and quoted with no new code. This is the strongest locality win in the design.
- **Wrong-screen handling is uniform.** Every node that is absent now returns `NotAvailable` with the screen and Navigator routes, instead of each handler re-implementing "are we in a Match?".
- **Waits are one predicate language over one Journal.** "Round ends", "Victory", "Cash ≥ 2000" and "the victory screen is up" are the same mechanism, and other clients (a dashboard, a recorder, a Python script) tail the same `/v1/events`.
- **Game updates break one kind, not the mod.** Probes plus `degraded` status plus capability-driven tool hiding mean a renamed `CorvusManager` loses the spellbook only.
- **New Heroes and Modes are mostly data.** Mode ids, Tower Types and targeting enums come from the live manifest; `hero-panel.buttons` covers simple new panels; `Btd6McpApi.Register` lets other mods add kinds.
- **Other clients** need no MCP: the six verbs plus `describe` are a full, self-describing HTTP surface.
- **Testability**: the IL2CPP code is reduced to providers; everything with logic (routing, gating, quoting, waiting, navigating, composing, fitting) is in Core and tested against FakeWorld.

### Where leverage is thin, or the design costs something

- **Providers are still per-feature IL2CPP code.** The graph does not remove the work of finding `PrimeTowerShopItem` or the MK buy button; it only gives that work a uniform home. Each provider is shallow by intent.
- **Stringly-typed paths and `JsonObject` args** lose compile-time checking across the seam. The schema-in-manifest and the conformance suite partly replace it, but a misspelt property is found at runtime.
- **Two tool tiers** cost description work and make Claude choose. Generic `btd6_do` is powerful but less discoverable, and LLM reliability with path-and-affordance calls is unproven; curated tools are the mitigation, at the price of a second mapping to maintain.
- **The manifest is large and changes** (a Match start adds `/match` kinds, a new **Unlock** changes enums). ETag caching and `list_changed` handle it, but tool lists that move under Claude can confuse it; curated tools are only hidden, never renamed.
- **The predicate language and Composites are a small interpreter** in Core. That is real code to keep correct, justified only if waits and macros keep multiplying.
- **Generality has a cost even where v1 does not need it**: `Extensions`, `/v1/events`, `CassetteBridge` and `/v2` coexistence are bets on future clients. If no second client appears, the obvious per-operation design would have been less code for the same v1.
- **Purchase never navigates implicitly** (example b), which adds a round trip but keeps a Purchase from ever landing on an unexpected screen.
