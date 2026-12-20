# btd6-mcp research: index and synthesis

Research date: 2026-12-19. Target: Steam BTD6 build 27219645 (probably v58.2), Unity 6000.3.28f1, IL2CPP, metadata v39. No MelonLoader is installed yet.

This file indexes the six research notes, records the decisions they support, lists what we still have to verify, and lists what we must not do. Every claim here is cited in the note it comes from. The five claims the build depends on most were re-checked against primary sources in this pass (§2). Nothing in this research decompiled or copied game code.

## 1. Index

| File | Covers |
|---|---|
| [01-melonloader-and-mod-helper-setup.md](01-melonloader-and-mod-helper-setup.md) | MelonLoader version choice, install and first launch (Il2Cpp assembly generation), Mod Helper version, `btd6.targets` and the mod template, lifecycle hooks, ModSettings, `HttpListener` in IL2CPP mods, main-thread dispatch, `UserData` paths |
| [02-in-game-state-and-actions.md](02-in-game-state-and-actions.md) | Entry points (`InGame.instance.bridge`), reading cash, lives, round and towers, costs and discounts, the place, upgrade, sell, target, ability and round calls, the map coordinate system, paths and areas, world↔screen conversion, event hooks, cheat paths to avoid |
| [03-heroes-powers-instas-special-panels.md](03-heroes-powers-instas-special-panels.md) | Tower and hero ids, the 14 paragons, hero select and in-match hero state, powers (models, owned counts, the vanilla `PrimePower` flow), Insta Monkeys (`PrimeInsta`, where `ConsumeInstaTower` runs), the Geraldo shop, the Corvus spellbook (`CorvusManager`), Rosalia and other special heroes |
| [04-menus-profile-and-purchases.md](04-menus-profile-and-purchases.md) | `MenuManager` and menu names, popups, starting a game (`InGameData` + `UI.instance.LoadGame`), continue, restart and quit, victory and defeat screens, mode detection, read-only profile fields, current events (NK Open Data API), purchases driven through the game's own UI |
| [05-mcp-sdk-and-node-side.md](05-mcp-sdk-and-node-side.md) | MCP TypeScript SDK v2 vs v1, `registerTool`/`serveStdio`, images, annotations and `requiresUserInteraction`, errors, registering with Claude Code and Desktop, npm packaging, screenshot capture and the grid overlay (sharp), testing |
| [06-prior-art.md](06-prior-art.md) | Existing BTD6 MCP servers and bots (trqlmao/btd6-bot, claytomode/bloons-mcp), screen bots, in-game mods, Mod Helper's flag-mode logic, the Ninja Kiwi EULA, data licensing, the GPL-vs-MIT question |

### Corrections made in this pass

Where two notes disagreed, I checked the primary source and fixed the note that was wrong. Each fix is marked in place with a "Correction (synthesis pass)" note.

1. **01 §3.3 hook table.** `OnDefeat` patches `UnityToSimulation.Lose`, and `OnRoundStart`/`OnRoundEnd` patch `Simulation.RoundStart`/`Simulation.RoundEnd`. The table had said `Simulation.OnDefeat/OnRoundStart/OnRoundEnd`. The source is the `[HarmonyPatch]` attributes in `Patches/Sim/*.cs` @ `1ba9e4efa0`. Doc 02 was already right.
2. **03 §6 threading.** The note said to call Mod Helper's `TaskScheduler.ScheduleTask` from the HTTP thread. That is unsafe: it uses `MelonCoroutines.Start`, which is not thread-safe (doc 01 §4.2). The fix is a `ConcurrentQueue` drained in `OnUpdate`.
3. **05 §5.4 camera.** The note said to use `Camera.main`. BTD6 tags no camera `MainCamera` (doc 02 §4.4), so use `InGame.instance.sceneCamera`.
4. **06 §5 events source.** The note said `data.ninjakiwi.com` returned 403 and that in-game reads cover "current events". I re-ran `curl` on 2026-12-19 and `/btd6/races`, `/bosses`, `/ct`, `/odyssey` and `/challenges/filter/daily` all returned HTTP 200. Doc 04 found no in-game events API. The NK Open Data API is the v1 source.
5. **02 §3.8 powers and instas.** I added a cross-reference to doc 03's vanilla `PrimePower`/`PrimeInsta` flow and made it the default. `bridge.ActivatePower` and `CreateTowerAt(isInstaTower: true)` may skip consumption.

Remaining differences that are not errors:
- Docs 01 and 05 propose different token-file paths. Decision 3.6 picks one.
- Doc 04 says to "warn or block" in flaggable modes, while doc 06 says to refuse. Decision 3.8 picks one.

## 2. Spot-checks of the most important claims (primary sources, this pass)

| # | Claim | Result | Source checked |
|---|---|---|---|
| 1 | MelonLoader v0.7.3 and v0.7.4 Windows assets and sizes | **Confirmed.** v0.7.4 (2026-12-19T01:52Z): `MelonLoader.x64.zip`, 25,090,034 B. v0.7.3 (2026-05-14): 20,155,622 B. v0.7.2: 17,710,480 B. All are non-prerelease. | `gh api repos/LavaGang/MelonLoader/releases` |
| 2 | Mod Helper 3.6.15 targets v58.2 | **Confirmed.** `ModHelper.cs@3.6.15` line 23: `internal const string WorksOnVersion = "58.2";`. The release (2026-12-13T22:28Z) has `Btd6ModHelper.dll` at 9,100,288 B. | `gh api .../contents/BloonsTD6 Mod Helper/ModHelper.cs?ref=3.6.15`, `releases/latest` |
| 3 | Tower placement API | **Confirmed shape; parameters 9-12 still UNCONFIRMED.** Mod Helper `ModTest.cs@1ba9e4efa0` L524-527 calls `bridge.CreateTowerAt(inputId, at, towerModel, ObjectId.Invalid, false, new Action<bool>(...), ignoreInventoryChecks:, ignorePlacementChecks:, costOverride:)`. Because those are named arguments, the three parameter names exist in the current interop. bloons-ML `PlayerProbe.cs@ea6b210` L289-299 passes 12 positional arguments ending `false, false, false, -1, true, -1`. rrbtd6's sim-side `InputManager.CreateTowerAt` has the matching order `(pos, model, forId, insta, ignoreInv, ignorePlace, editor, -1, deductCash, -1)` (`SimRecorder.cs@611dfde` L468-474). So the most likely bridge order is `(inputId, pos, model, forTowerId, isInsta, callback, ignoreInventoryChecks, ignorePlacementChecks, editor?, costOverride?, deductCash?, ?)`. | Files named, read through `gh api` |
| 4 | Upgrade API | **Confirmed.** `ModTest.cs@1ba9e4efa0` L549: `bridge.UpgradeTower(bridge.GetInputId(), tower, path, 0, new Action<bool>(...))`. L570: `bridge.UpgradeTowerParagon(bridge.GetInputId(), tower, 0, ...)`. bloons-ML L357 calls the same `UpgradeTower`. The `0` argument is still unnamed. | same |
| 5 | MCP SDK version and `registerTool` | **Confirmed.** npm `@modelcontextprotocol/server` latest is **2.6.0**, with deps `zod ^4.2.0`, `@modelcontextprotocol/core 2.6.0` and `@opentelemetry/api ~1.9.0`, and `engines.node >=20`. Its exports include `.` and `./stdio`. `@modelcontextprotocol/sdk` latest is 1.32.3, with peer `zod ^3.25 \|\| ^4.0`. `packages/server/src/server/mcp.ts@v2.6.0` L1128-1168: `registerTool` config has `title?`, `inputSchema?` (Standard Schema, or a raw ZodRawShape on a deprecated overload), `outputSchema?`, `annotations?`, `_meta?`. `packages/server/src/stdio.ts@v2.6.0` exports `serveStdio` and `StdioServerTransport`. `serveStdio.ts` has `legacy?: 'serve' \| 'reject'`, and `'serve'` is the default. The npm name `btd6-mcp` still returns 404, so it is free. | registry.npmjs.org; `gh api repos/modelcontextprotocol/typescript-sdk/contents/...?ref=v2.6.0` |

## 3. Decisions this research supports

### 3.1 MelonLoader
- **Ship and document v0.7.4 as the target, and keep v0.7.3 as the fallback. Gate the choice on a smoke test in week one.**
  - v0.7.4 fixes the two failures players reported on BTD6 with Unity 6000.3: the Il2CppInterop `GetFieldDefaultValue` hook on Unity 6000.x, and the `CloseHandle` thread-cleanup crash (PR #1248). The thread-cleanup fix matters directly to a mod that runs its own listener thread.
  - v0.7.3 is the version players already run on BTD6 with Unity 6000.3 (MelonLoader issue #1159), but with intermittent native crashes.
  - Mod Helper has not endorsed 0.7.4 yet. Its Install Guide still says 0.7.2, and its Thunderstore minimum is 0.7.3.
  - If 0.7.4 fails the smoke test, document 0.7.3.
- Assets:
  - **v0.7.4:** https://github.com/LavaGang/MelonLoader/releases/download/v0.7.4/MelonLoader.x64.zip, **25,090,034 bytes**. The proxy is `winhttp.dll`.
  - **v0.7.3:** https://github.com/LavaGang/MelonLoader/releases/download/v0.7.3/MelonLoader.x64.zip, **20,155,622 bytes**. The proxy is `version.dll`.
  - When moving from one to the other, delete the old proxy DLL first.
- Never use 0.6.2, 0.7.1, or anything at or below 0.7.2-ci.2332. These are on Mod Helper's unstable list and flagged by its updater.
- The first launch needs internet, because MelonLoader downloads Cpp2IL `2022.1.0-pre-release.21`, Il2CppInterop and UnityDependencies `6000.3.28`. It writes `<GAME>/MelonLoader/Il2CppAssemblies` and regenerates it whenever the `GameAssembly.dll` hash changes.

### 3.2 BTD6 Mod Helper
- **Use 3.6.15** (`WorksOnVersion = "58.2"`). `Btd6ModHelper.dll` goes in `<GAME>/Mods/`.
- The build imports `btd6.targets`, which is either Mod Helper's generated copy in `Documents/BTD6 Mod Sources` or a vendored copy. Set `BloonsTD6` through a git-ignored `Directory.Build.props`. The csproj targets `net6.0`. Merge any NuGet dependency with `<IncludeLibs>`, though the BCL alone is preferred.
- In CI, use `doombubbles/btd6-ci-dependencies` (updated for v58.2) for the Il2Cpp reference stubs. Never commit generated assemblies.
- Override `OnApplicationStart` or `OnInitialize`. `OnInitializeMelon` is sealed. Use Mod Helper hooks for the event log and the waiters: `OnMatchStart`, `OnRestart`, `OnMatchEnd`, `OnRoundStart`, `OnRoundEnd`, `OnVictory`, `OnDefeat`, `OnTowerPlaced`, `OnTowerUpgraded`, `OnTowerSold(Tower, float)` and `OnAbilityCast`.

### 3.3 HTTP server and threading model (C# mod)
- **Server:** `System.Net.HttpListener` on `http://127.0.0.1:7643/`. Run it on **one long-lived background thread** that starts in `OnApplicationStart` and stops in `OnApplicationQuit`/`OnDeinitializeMelon`. Use `System.Text.Json`. Fall back to `localhost`, then to a minimal `TcpListener(IPAddress.Loopback)` server, if HTTP.sys registration fails without admin rights. Kestrel is not available.
- **Dispatch:** the HTTP thread never touches an Il2Cpp or Unity object, not even `Il2CppSystem.String`. It parses the request, checks the token, and enqueues a `Job` on a `ConcurrentQueue<Job>`. Each job has a `TaskCompletionSource` (`RunContinuationsAsynchronously`), a deadline and an atomic state. `OnUpdate` drains jobs within a per-frame time budget. Jobs serialize results to plain .NET DTOs on the main thread.
- **Multi-frame jobs** (menu navigation, wait for round end, place-and-wait-for-callback, screenshots at `WaitForEndOfFrame`) start a main-thread coroutine (`MelonCoroutines.Start` / Mod Helper `TaskScheduler`) from inside the job. They complete the TCS when done. Never start a coroutine from the HTTP thread.
- **Bridge actions are queued.** After `CreateTowerAt`, `UpgradeTower` and similar calls, wait for the `Il2CppSystem.Action<bool>` callback or for `bridge.actions.Count == 0`, with a frame timeout. Then report. Find a new tower by diffing tower ids. Do not cache Il2Cpp references across frames. Look objects up again by `ObjectId` on every job, to limit the IL2CPP GC crash class seen in #1159.
- **Guards:** fail fast with a typed "busy/loading/wrong screen" error when `InGame.instance` or `Game.instance` is null, or when `MenuManager.instance.IsTransitioning` is set.

### 3.4 In-match action paths (the normal player path only)
- Place towers with `bridge.CreateTowerAt(...)`, with checks on and no cost override. Pass the values bloons-ML uses (`false, false, false, -1, true, -1`) until the interop names confirm them. Pre-check with `bridge.CanPlaceTowerAt` or `QueryPlacementPosition`.
- Upgrade with `bridge.UpgradeTower(inputId, id, path, 0, cb)` and `UpgradeTowerParagon(inputId, id, 0, cb)`. Get prices and permission from `TowerToSimulation.GetUpgradeCost(...)` or `towerManager.CanUpgradeTower(..., ref cost)`.
- Sell with `bridge.SellTower(inputId, id)`. Read the refund from `OnTowerSold`.
- Set targeting with `tower.SetTargetType(tt)`, where `tt` comes from `towerModel.targetTypes`.
- Use abilities with `Ability.IsReady(false) && CanUseAbility()`, then `Activate(false)`. Targeted abilities go through the game's own `CustomInput` (prime, then commit): the **Ability**'s button opens its targeting mode, and the click on the **Ability Target** commits it (corrected 2026-12-20, see Q4).
- Start rounds with `bridge.StartRound()`. Fast-forward is the static `TimeManager.FastForwardActive`. Auto-start uses `bridge.SetAutoPlay(bool)`.
- **Powers, Insta Monkeys and Geraldo items use the game's UI input modes:** `InputManager.PrimePower`, `PrimeInsta` and `PrimeTowerShopItem`, then a commit at a world position. This is the path where the game consumes owned powers and instas (`Btd6Player.ConsumeInstaTower`). Corvus uses `CorvusManager.CanSpellBeCast`/`CastSpell`, or clicks on the spellbook UI.
- **Menus and game flow:**
  - Start a game: `InGameData.CreateNewInstance()`, then `Editable.SetupNormalGame`, then set `selectedMap`/`selectedDifficulty`/`selectedMode`, then `UI.instance.LoadGame(...)`. Do this only from a settled main menu, and only after checking `GetSavedMap`.
  - Restart with `InGame.instance.RunRestart()`.
  - Quit with `InGame.instance.ReturnToMainMenu().StartCoroutine()`, because of the v58.0 `GoToMainMenu` regression.
  - Enter freeplay or continue by invoking the victory or defeat screen's own buttons.

### 3.5 Coordinates and screenshots
- The API uses **simulation/world coordinates**. The origin is the map centre, +x points right and +y points down on screen. The playable area is about x −150…150, y −116…116.
- **The mod captures the screenshot (Option A).**
  - In an end-of-frame coroutine, call `Texture2D.ReadPixels` on the back buffer, then `ImageConversion.EncodeToJPG`, then `.ToArray()`, then destroy the texture. Fall back to the unstripped `ScreenCapture.CaptureScreenshotAsTexture`.
  - The mod returns the image plus an affine world→pixel fit. The fit comes from sampling `InGame.instance.GetWorldFromPointer` at several screen points, together with a residual.
  - Node resizes the image to a 1568 px long edge by default (2576 max), then composites the SVG grid with sharp 0.35.x.
  - Window capture from Node (Option B, `node-screenshots`) is not in v1.

### 3.6 Auth token hand-off
- On first run the mod generates a 32-byte random token. It writes `{ "port": 7643, "token": "<hex>" }` to **`<GAME>/UserData/btd6-mcp/connection.json`**. This combines doc 01's folder with doc 05's JSON shape.
- Node reads the file on each connect attempt, from `BTD6_GAME_DIR` or the default Steam path. `BTD6_MCP_TOKEN` and `BTD6_MCP_PORT` override it.
- The token is never stored in a ModSetting, so it does not show in the in-game settings UI.

### 3.7 Node side: SDK and tooling versions
- `@modelcontextprotocol/server@^2.6.0` (v2, stable, 2026-07-28 spec) with `serveStdio(createServer)`. Its default `legacy: 'serve'` also serves 2025-era hosts.
- `zod@^4.2` with `z.object` schemas, `.describe()` on every field, `outputSchema` plus `structuredContent`, and permissive output schemas.
- Use `@modelcontextprotocol/client@^2.6.0` (dev) for tests. Do **not** start on `@modelcontextprotocol/sdk` 1.x: its fixes are guaranteed only until about 2027-01.
- Log only to stderr. ESM (`"type": "module"`). `bin: { "btd6-mcp": "dist/index.js" }` with a shebang. `engines.node >=20.9`, the floor sharp needs.
- Tests use Vitest 5.x, which needs Node 22.12+ for development and CI. The npm package name `btd6-mcp` is free.
- Annotations follow doc 05 §2.5. Currency-spending tools carry `destructiveHint: true`. They get `_meta["anthropic/requiresUserInteraction"]: true` only when the user turns on the "confirm purchases" setting.
- Document `node <abs path>\dist\index.js` as the most reliable Windows command. `npx -y btd6-mcp`, with a `cmd /c` fallback, is the alternative.

### 3.8 Safety gating
- **Refuse all actions** (reads stay allowed) when Mod Helper's `Game.instance.CanGetFlagged()` is true, which covers races, public co-op and Odyssey. Also refuse in ranked bosses, Contested Territory and other leaderboard events, detected from `InGameData.CurrentGame` (`gameType`, `dcModel.chalType`, `bossData.bossRankedMode`, `gameEventId`).
- Report `IsAccountFlagged()` (`Btd6Player.IsFlagged`) as read-only data.
- `SessionData` flags are Mod Helper's own heuristics from which screens were opened, so combine them with the `InGameData` fields.
- Spend currency only by invoking the game's own buy buttons and popups. Never use a method that takes the cost as an argument.

## 4. Open questions: verify against the generated Il2Cpp assemblies after install

These can only be answered once MelonLoader has generated `<GAME>/MelonLoader/Il2CppAssemblies/Assembly-CSharp.dll` for build 27219645. Answer them by reading the generated signatures (an IDE's metadata view or `ilspycmd` on our generated proxies, without opening the game's code bodies) and by testing at runtime. Doc 04's planned debug tools, `ui_inspect` and `ui_click`, cover the UI items.

**Signatures (read from the interop):**
1. Parameter names and types 9-12 of `UnityToSimulation.CreateTowerAt`, and the meaning of the 5th `bool` (probably `isInstaTower`). Source docs: 02, 03, 06.
2. The 4th argument of `UnityToSimulation.UpgradeTower` and the 3rd of `UpgradeTowerParagon`, both always `0` in the sources. Also the `bool` in `GetAllAbilities(inputId, bool)`. Source docs: 02, 06.
3. Whether a bridge-level targeting method exists (`UnityToSimulation.SetTargetType`/`ChangeTargetType`), and the API for target points on Mortar, Dartling and similar towers. Source doc: 02.
4. The signature of `bridge.ActivateAbility`, and whether a bridge `CastCorvusSpell` exists. Source docs: 02, 03.
   **Answered (2026-12-20, 58.2 interop, signatures and disassembly read statically):** `UnityToSimulation.ActivateAbility(int inputId, ObjectId abilityId)` is the only overload. An **Ability** that needs an **Ability Target** goes through the UI's `CustomInput` instead: `AbilityButton.CheckAndActivateAbility` primes it (`InputManager.PrimeCustomInput`), and the input's `CursorUp` commits through `ApplyAbilityCustomInputData`, which the sim runs without checking the target again. The mod does not call that directly; it is banned (§5). Overclock's target is a **Tower** (`objectIdValue`), not a position. No `CastCorvusSpell` was looked for in this pass.
5. `UI.LoadGame` bools 4 and 5, `LoadGameEnumerator` bool 6, and `SetupNormalGame`'s second argument. Whether `ModeScreen.OnModeSelected` still exists. `InGame.Restart` vs `RunRestart`. Source doc: 04.
6. Whether a public sell-value getter exists, or whether we must use `worth × sellMultiplier`. Whether a single placement-cost-with-discounts helper exists, or whether we port CopyPasteTowers' math. Source doc: 02.
7. Profile field names: the `powersData[name]` count (`Quantity`?), the profile `InstaTowerModel` namespace and its tiers and quantity fields, and hero `xp` on `Simulation.Towers.Behaviors.Hero`. Source docs: 03, 04.
8. Every Mod Helper hook target (`InGame.StartMatch`, `Simulation.RoundStart/RoundEnd`, `UnityToSimulation.Lose`, `InGame.OnVictory`) still exists in v58.2. Re-check after every game update. Source docs: 01, 02.

**Runtime behaviour (spike tests):**

9. MelonLoader 0.7.4 vs 0.7.3 stability with Mod Helper 3.6.15 on Unity 6000.3.28f1. What happens if `version.dll` and `winhttp.dll` are both present. Source doc: 01.
10. Whether `HttpListener` can register `http://127.0.0.1:7643/` as a non-admin user. Source doc: 01.
11. Whether `OnUpdate` keeps ticking during loading screens, and which singletons are null at that time. Source doc: 01.
12. Whether `CreateTowerAt` with checks on rejects synchronously (callback `false`) or queues. Use bloons-ML's acceptance cases: exact, fractional, occupied, on track, no cash. Source docs: 02, 06.
13. Whether the `PrimePower`/`PrimeInsta`/`PrimeTowerShopItem` + commit flow consumes **exactly one** owned power or insta. Also find the cleanest way to commit at an exact world coordinate: override `CursorPositionWorld` then call `TryPlace()`, or use `CreatePlacementTower(pos)`. Source doc: 03.
14. Whether `UnityToSimulation.UpgradeHeroToLevel` charges cash itself. Source doc: 03.
15. Screenshots: whether `ReadPixels` returns a non-black image under D3D12, whether it is vertically flipped, whether the HUD is included, how long encoding takes, and whether the affine fit through `GetWorldFromPointer` holds on every map. Source docs: 02, 05.
16. Mode ids from `dcModel.chalType`/`gameType` for dailies, races, Odyssey, CT, boss rush and ranked bosses. Source docs: 04, 06.
17. Whether starting a new game on a map with a save overwrites it silently or prompts. Source doc: 04.

**UI elements to pin with `ui_inspect`:**

18. The buy buttons for Monkey Knowledge (selected panel), hero unlock, the main-menu powers and insta shop, and the upgrade-screen selection method. Source doc: 04.
19. The regular `DefeatScreen` MM-continue button and the `VictoryScreen` freeplay handler. Source docs: 02, 04.
20. How to unlock a new tower with XP. The flow is unknown. Source doc: 04.
21. The hero-select "Select" button, the TSM toggle buttons (Quincy Focus Stance and Zephyr Sense, any Rosalia mode button, DanDMonke Redeploy), and whether `PerformCustomUIAction` drives them. Also Geraldo's runtime stock and item-button class. Source doc: 03.

**Node side:**

22. Whether native Windows still needs `cmd /c npx`. How image results count against `MAX_MCP_OUTPUT_TOKENS`. Whether tsdown keeps the shebang, and whether TS 7 works with it. Whether `z.looseObject`/`.passthrough()` output schemas survive in SDK v2. Source doc: 05.

**Project decisions (not technical):**

23. **License: GPL-3.0 (Mod Helper) vs MIT.** The options are in doc 06 §5. A cautious choice is to license the C# mod GPL-3.0 and the TypeScript server MIT. Decide before the first public release.
24. The exact wording of NK's "Account Flagged for Hacking" support article (8174850681745), and whether boss, CT and challenge modes are flag-sensitive. A human should read the article. Source doc: 06.

## 5. What we must not do

**Copyright and data**
- Do not decompile the game or copy its code. Do not commit generated `Il2CppAssemblies`, Cpp2IL output, or game DLLs, in the repo or in CI artifacts. CI uses `doombubbles/btd6-ci-dependencies` stubs.
- Do not ship game data. That covers tower, upgrade, map, path, price, power and Geraldo tables, and data dumps. Read everything from the live `GameModel` at runtime. Tests use small hand-made fixtures.
  - Mod Helper's `btd6-game-data` export is unlicensed.
  - cyberquincy is AGPL, the wikis are probably CC BY-SA, and AutoBTD6 is unlicensed. None of them can go into the repo.
  - Tower and hero id strings are allowed as API keys. Doc 03's tables are for reference, not for hardcoding.
- Do not copy code from unlicensed or GPL repos into the MIT code. That includes AutoBTD6, rrbtd6's decompilation notes, BetterBTD, SacrificeHelper, Mod Helper's GPL source, Timotheeee and racktide (license unchecked). Short attributed snippets in research notes are fine; write our own implementations.

**Ninja Kiwi policy and the user's scope (no progression manipulation)**
- Do not write profile data. That covers `monkeyMoney`, `knowledgePoints`, `acquiredKnowledge`, `acquiredUpgrades`, `unlockedTowers`, `unlockedHeroes`, `towerXp`, `xp`, `powersData`, `instaTowers` and `mapInfo.UnlockMap`. Never call `Btd6Player.Save()`/`SaveNow()`, `GameExt.AddMonkeyMoney`/`SetMonkeyMoney`, `GainTrophies` or `ConsumeInstaTower` directly.
- Do not expose cheat or bypass paths:
  - `InGame.AddCash/SetCash/AddHealth/SetHealth/SetMaxHealth` and `sim.health.Value = ...`.
  - `bridge.SetRound` and `spawner.SetRound`, `SpawnBloons`.
  - `TowerManager.CreateTower`, and `CreateTowerAt` with `ignore*Checks: true` or a `costOverride`.
  - `IsImmediateMode`, `Ability.Activate(true)`, `Hero.UpgradeToLevel` and `Hero.AddXp`.
  - `ApplyAbilityCustomInputData`, `SetAbilityCustomInputData`, `AbilityToSimulation.ApplyCustomInputData` and writing `objectIdValue`: the mod never builds **Ability Target** data; only the game's `CustomInput.CursorUp` does, after its own valid-target and Paragon checks.
  - Writing `ParagonTower.investmentInfo`.
  - `simulation.powerManager.Activate(...)`, which hands out free powers.
  - `bridge.ContinueFromCheckpoint`/`ExecuteContinueFromCheckpoint`, which take the cost as an argument.
  - Building ranked or event game data by hand (`SetupBossChallenge` etc.).
- Do not act in modes where a modded client gets flagged (races, public co-op, Odyssey). By default, also do not act in ranked bosses, CT or leaderboard events.
- Do not claim the mod is safe or undetectable. Mod Helper's `CleanProfile` itself says it does not prevent flagging.
  - The README must warn that Ninja Kiwi tolerates modified clients only for private single-player and private co-op play.
  - It must warn that the EULA's Limited License forbids "autoplay, bot" without consent, so an AI player plausibly falls under it.
  - It must warn that accounts can be flagged or suspended, and recommend a separate account.
- Do not leave the local API unauthenticated or bound beyond loopback.

## 6. Setup findings from the first real install (2026-12-19)

These come from installing on the author's machine (Windows 11, Defender on, .NET 10 SDK only), not from documentation.

1. **Microsoft Defender quarantines MelonLoader v0.7.4's `winhttp.dll`** as `Trojan:Win32/Wacatac.B!ml` within seconds of extraction. The zip's SHA-256 matched GitHub's published digest, `sha256:1cf09689…a03a`. The `!ml` suffix marks a machine-learning heuristic rather than a signature match, and the build was hours old. With the proxy DLL gone, the game starts unmodded, with no MelonLoader log. **v0.7.3's `version.dll` was not flagged.** Use v0.7.3 (digest `sha256:5b2b2f3d…a416`) until v0.7.4 has a clean reputation.
2. **MelonLoader 0.7.3 needs the .NET 6 runtime (x64); .NET 10 alone is not enough.** Without it, the log shows `Using .NET runtime: …\host\fxr\10.0.13\hostfxr.dll`, then `[ERROR] Failed to initialize a .NET domain`. It then downloads `https://aka.ms/dotnet/6.0/dotnet-runtime-win-x64.exe` and runs it, and the game hangs with no visible installer window. Fix: `winget install --id Microsoft.DotNet.Runtime.6 --exact`. This needs an admin prompt, and .NET 6 is out of support. After the fix, the first launch generated 152 assemblies in `MelonLoader/Il2CppAssemblies` and loaded Mod Helper 3.6.15 in about 60 s.
3. The setup wizard must check both before the first launch: that a `Microsoft.NETCore.App 6.` runtime is present, and that the proxy DLL still exists a few seconds after extraction.
