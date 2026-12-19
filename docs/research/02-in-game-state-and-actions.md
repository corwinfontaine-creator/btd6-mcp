# 02 — In-match state and actions (BTD6 IL2CPP, via BTD6 Mod Helper)

Research date: 2026-12-19. Target: Steam BTD6 build 27219645 (about v58.2), Unity 6000.3.28f1, IL2CPP.

Method: I read only open-source code: BTD6 Mod Helper and BTD6 mods on GitHub. I did not decompile or open the game's own code. Class and member names below are the names that open-source mods call. A name counts as **CONFIRMED** when code updated in 2025-2026 calls it. It is **UNCONFIRMED** when I only inferred it, or only found it in old code.

> Warning: BTD6 renames members between updates. Mod Helper marks some hooks as removed, for example `TimeManager.SetFastForward`, and Timotheeee's older mods call a `CreateTowerAt` overload that has since gained parameters. Check every signature below against the interop assemblies that MelonLoader generates (`MelonLoader/Il2CppAssemblies/Assembly-CSharp.dll`) before relying on it.

## Sources (pinned commits)

| Short name | Repo @ commit (date) | Why it matters |
|---|---|---|
| **MH** | [gurrenm3/BTD-Mod-Helper @ `1ba9e4e`](https://github.com/gurrenm3/BTD-Mod-Helper/tree/1ba9e4efa0f9563760db9d2cedbff857c5dea664) (2026-12-16) | Extension methods, hooks, patches, and the `ModTest` helpers that wrap the bridge |
| **UU** | [doombubbles/UsefulUtilities @ `505430f`](https://github.com/doombubbles/UsefulUtilities/tree/505430fdc286c4617d8295a15b4a47a42b36b90b) (2026-12-02) | Code that plays the game in the normal way: auto-start, upgrade queueing, quick sell, auto-nudge placement, copy/paste with real discounted costs |
| **CPT** | [doombubbles/CopyPasteTowers @ `2a29416`](https://github.com/doombubbles/CopyPasteTowers/tree/2a29416d45801eff2a46bccd7ea51dd9b9cec740) (2026-06-29) | Same source as UU's CopyPasteTowers (discount math, target type, paragon degree) |
| **BML** | [chrismaghuhn/bloons-ML @ `ea6b210`](https://github.com/chrismaghuhn/bloons-ML/tree/ea6b210f4a7c66ad544837024d9df07776392fc8) (2026-10-27, game 57.4) | A probe that measures exactly what we need: placement, placement errors, upgrades, callbacks, and the bridge queue |
| **RR** | [blinkywink/rrbtd6 @ `611dfde`](https://github.com/blinkywink/rrbtd6/tree/611dfdee588926c30385219afdd61ea7746d6f9d) (2026-12-18, notes say 58.2) `tools/mod/SimRecorder/SimRecorder.cs` | The most complete current use of the bridge: paragons, abilities, targeted abilities, powers, Geraldo items, selling, round control, defeat/victory screens, map dump |
| **TIM** | [Timotheeee/btd6_mods @ `642ade0`](https://github.com/Timotheeee/btd6_mods/tree/642ade03bf59b59ee57a438d07df974c3cf37e74) (last touched 2026-05, much of the code is older) | `btd6ai` (an AI that plays the game), `chaos_mod`, `racemod`. Treat its signatures as **old** |
| **GK** | [GrahamKracker/StreamActions @ `467f525`](https://github.com/GrahamKracker/StreamActions/tree/467f525048ee2bc59c2fd19e17ab19e804eb308a) (2025-06-06) | `Map.CanPlace` with `CanPlaceReturnData`, `TowerManager.CreateTower` |

RR's comments cite decompiled addresses ("VERIFIED-DECOMP 58.2 @0x…"). From RR I take only the **public API names its source calls**. I took nothing from its decompilation notes.

---

## 1. Entry points

| Thing | How to get it | Evidence |
|---|---|---|
| Current match UI object | `InGame.instance` (`Il2CppAssets.Scripts.Unity.UI_New.InGame.InGame`); `null` outside a match | MH `Extensions/InGameExt.cs`; MH `ModTest.IsMainMenuReady` checks `InGame.instance == null` |
| Bridge (Unity ↔ sim) | `InGame.instance.bridge` (type `Il2CppAssets.Scripts.Unity.Bridge.UnityToSimulation`). There is also a static `InGame.Bridge` | MH `InGameExt.GetUnityToSimulation => inGame.bridge`; UU uses `InGame.Bridge` everywhere (`QuickSell.cs`, `UpgradeQueueing.cs`) |
| Simulation | `InGame.instance.bridge.Simulation` (also lower-case `.simulation`). MH ext `InGame.GetSimulation()`. MH static `Simulation.Current` / `UnityToSimulation.Current` (C# 14 `extension` blocks) | MH `InGameExt.cs`, `SimulationExt.cs`, `UnityToSimulationExt.cs` |
| Match GameModel (difficulty and Monkey Knowledge applied) | `InGame.instance.bridge.Model` or MH `InGame.GetGameModel()` (= `simulation.model`) | MH `InGameExt.GetGameModel`; MH Wiki [BTD6-Internal-Structure.md](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4efa0f9563760db9d2cedbff857c5dea664/Wiki/BTD6-Internal-Structure.md) ("Cloned GameModels": the match clone has "Monkey Knowledge, Difficulty based pricing, CHIMPS rules") |
| Base GameModel (Medium prices, no MK) | `Game.instance.model` | same wiki page |
| Tower manager | `sim.towerManager` / MH `InGame.GetTowerManager()` | MH `InGameExt.cs` |
| Map (sim) | `sim.map` / `sim.Map` / MH `InGame.GetMap()` | MH `InGameExt.GetMap`; RR `DumpMap` |
| Player input id | `bridge.GetInputId()`. Every bridge action takes it as its first argument | MH `ModTest`, UU, RR, BML |
| Sim-side InputManager | `sim.GetInputManager(inputId)` (different from the UI's `InGame.instance.InputManager`) | RR `Recorder.PlaceAt` |
| UI InputManager | MH ext property `InGame.instance.InputManager` (= `playerContexts.First().inputManager`) | MH `InGameExt.cs` (bottom `extension` block); UU `CopyPasteTowers` |
| Scene camera | `InGame.instance.sceneCamera` (Unity `Camera`) | MH `Patches/InGame/InGame_StartMatch.cs` (tags it `MainCamera`); TIM `chaos_mod`, `freecam` |

**Threading:** every call here touches Unity or IL2CPP objects, so it must run on the Unity main thread. The pattern every source above uses is `OnUpdate` plus `MelonCoroutines.Start(...)`. The HTTP server therefore has to hand requests to the main thread through a queue that is drained in `BloonsTD6Mod.OnUpdate`. (This is a design inference; no source contradicts it.)

---

## 2. Reading state

### 2.1 Cash, lives, round

```csharp
// MH Extensions/InGameExt.cs
public static Simulation.CashManager GetCashManager(this InGame inGame, int index = 0) =>
    inGame.GetSimulation()?.cashManagers?._entries[index]?.value;
public static double GetCash(this InGame inGame) => inGame.GetCashManager().cash.Value;
public static double GetHealth(this InGame inGame) => inGame.GetSimulation().health.Value;
public static double GetMaxHealth(this InGame inGame) => inGame.GetSimulation().maxHealth.Value;
```

- Cash through the bridge: `bridge.GetCash(inputId)` (BML `PlayerProbe.State`). Through the sim: `sim.GetCash(-1)` (RR, many places). MH `AddCash`/`SetCash` exist, but **do not expose them**: they change cash outside normal play, and the project scope forbids that.
- Lives: `sim.health.Value` and `sim.maxHealth.Value` (BML `State`). There is also the property `sim.Health` (RR, UU `UnFastForwardOnDanger`).
- Round: `bridge.GetCurrentRound()` is **0-based**. The round the game displays is `GetCurrentRound() + 1` (RR comment on `TowerSpec.place_round`: "GetCurrentRound + 1 = the round number the game shows"). Also `sim.GetCurrentRound()`.
- End round: `bridge.GetEndRound()` (UU `BetterAutoStart`; TIM `btd6ai`), and `sim.map.spawner.endRound` (RR line ~1332).
- Rounds active (a wave is running): `bridge.AreRoundsActive()` (BML `PlayerProbe.Run`/`State`).
- `sim.map.spawner.spawnedRound` (BML `State`).
- Round and sim time: `sim.roundTime.elapsed` and `sim.time.elapsed` are sim steps (BML).
- CHIMPS starts internally at round index 5 (= round 6). The game-mode id for CHIMPS is `Clicks` (BML `PlayerProbe` comment `TargetRoundInternal`; BML `mod/README.md` output-format table).

### 2.2 Game speed, auto-start

- Fast forward state is static: `TimeManager.FastForwardActive`. It can be read and set; UU's `UnFastForwardOnDanger` sets it to `false`, and RR sets it to `true`. RR fully qualifies the class as `Il2CppAssets.Scripts.Simulation.TimeManager`. Related statics used by MH `Patches/Sim/TimeManager_Update.cs`: `TimeManager.gamePaused`, `TimeManager.coopPaused`, `TimeManager.inBetweenRounds`, `TimeManager.replayTimeScaleMultiplier`, `TimeManager.FastForwardTimeScale` (getter).
- `TimeManager.SetFastForward` **was removed**. MH marks `OnFastForwardChanged` `[Obsolete("TimeManager.SetFastForward was removed")]` (MH `BloonsTD6Mod.cs`). TIM `btd6ai` calls `bridge.SetFastForward(true)`, but that code is **old/UNCONFIRMED** for v58.
- Auto-start: the live flag is `bridge.simulation.autoPlay`, and the setter is `bridge.SetAutoPlay(bool)`. The persisted player setting is `Game.instance.GetPlayerProfile().inGameSettings.autoPlay`. UU `BetterAutoStart` sets both. `sim.pauseAutoPlay = true` skips one auto-start (UU, `Simulation.RoundEnd` prefix). `sim.blockAutoPlay` and `sim.matchJustWon` also exist (RR debug line ~2674).
- UI equivalent: `ShopMenu.instance.goFFToggle` (type `GoFastForwardToggle`). The Go/FF button GameObject is named `"FastFoward-Go"`, typo included (UU `BetterAutoStart`).

### 2.3 Map, difficulty, mode

- Map name: `bridge.Simulation.model.map.mapName` (BML `PlayerProbe.RunPart1`).
- Selected mode/difficulty/map: `InGameData.CurrentGame.selectedMode`, `.selectedDifficulty`, `.selectedMap` (BML; MH `ModTest.LoadIntoGame` writes `InGameData.Editable.selectedMap/Difficulty/Mode`).
- `InGame.instance.SelectedDifficulty` (MH `CostHelper.CostForDifficulty(int, InGame)`).
- `GameModel.difficultyId`, `gameMode`, `gameType`, `reverseMode` exist. BML notes that `gameMode`/`difficultyId` are **empty in the match GameModel**, so it falls back to `InGameData.CurrentGame` (BML `MapDumper.RememberGame` and README).
- `InGame.instance.GameType` (e.g. `GameType.Rogue`), `InGame.instance.IsCoop`, `ReviewMapMode`, `bridge.IsSpectatorMode` (UU `CopyPasteTowers.Update`). Use these to refuse unsupported contexts.
- Game version: `Application.version` (e.g. `"57.4"`) (BML).

### 2.4 Game over

There is no single "game over" flag that I could confirm. Use these signals together:

- `sim.Health <= 0` means defeat (RR uses it to detect defeat, lines ~1603/1625).
- MH hooks `OnDefeat` (postfix on `UnityToSimulation.Lose`) and `OnVictory` (postfix on `InGame.OnVictory`); see §6.
- UI screens: `Il2CppAssets.Scripts.Unity.UI_New.GameOver.DefeatScreen` / `VictoryScreen` / `SummaryScreen`, found with `Object.FindObjectOfType<…>()` (RR). The defeat scene is named `"DefeatUI"` (RR ~694).
- `sim.matchJustWon` (RR). Its exact meaning is UNCONFIRMED.

### 2.5 Towers

```csharp
// MH InGameExt
List<Tower> GetTowers(this InGame inGame, string name = null)            // sim Tower objects (factory "up" list)
List<TowerToSimulation> GetAllTowerToSim(this InGame inGame, string name = null) // bridge.GetAllTowers()
```

Per-tower fields that current mods read:

| Field | Source |
|---|---|
| `tower.Id` (`ObjectId`, `.Raw` uint, `.Id` int) | BML `TowerIds()`, RR |
| `tower.towerModel.name` (e.g. `"DartMonkey-200"`), `.baseId`, `.tiers` (int[3]), `.tier`, `.isParagon`, `.isSubTower`, `.appliedUpgrades` | BML, UU `QuickSell`, RR `Mains()` |
| Position in sim/world coords: `tower.Position.X/.Y` (SMath Vector3). `tts.GetSimPosition()` on `TowerToSimulation` | BML `State`; UU `TowerSelecting.cs` |
| `tower.worth` (total spent; drives the sell value) | BML, RR, UU `SacrificeHelper` |
| `tower.damageDealt` (pops), `tower.cashEarned` | RR (lines ~2369, ~3957) |
| `tower.TargetType` (current `TargetType`), `tower.towerModel.targetTypes` (allowed list, each has `.id`) | CPT `Copy()`; RR target selection |
| `tower.PlayerOwnerId`, `tower.owner` | CPT, UU |
| `tower.IsDestroyed` | UU `PruneQueue`, RR |
| `towerManager.GetTowerById(ObjectId)`, `towerManager.GetTowersByBaseId(string)` | UU `UpgradeQueueing`, `QuickSell` |
| `bridge.GetTowerFromId(ObjectId)` → TowerToSimulation (`.tower`, `.Def` = TowerModel, `.Id`, `.IsSelectable`) | BML `Upgrade`; UU |
| `bridge.GetSelection(Vector2 at, float radius)` → selectable under a point | MH `Patches/Maps/Map_CanPlace.cs` |
| Hero: `tower.entity`/behaviours → `Il2CppAssets.Scripts.Simulation.Towers.Behaviors.Hero` (`.xp`, `UpgradeToLevel(...)`) | RR ~1225 (we only **read** `xp`/level; `UpgradeToLevel` is a cheat) |
| Paragon degree: `tower.entity.GetBehavior<ParagonTower>().investmentInfo` (has `totalInvestment`), `UpdateDegree()` | CPT `Copy()`/`Tower_OnPlace`; RR comments |

**Sell value.** I found no public `GetSellPrice` call in current mods; **UNCONFIRMED**. The match GameModel has a `sellMultiplier` field (BML `matches/*` field list in its README). Use `worth × sellMultiplier` as an estimate, and confirm the real number in game (perhaps from the TowerSelectionMenu sell button text).

### 2.6 Costs (with difficulty and discounts)

1. **Base cost by difficulty.** MH `Api/Helpers/CostHelper.cs`:
   ```csharp
   public static int CostForDifficulty(int cost, string difficulty) // Easy .85, Medium 1, Hard 1.08, Impoppable 1.2
   public static int CostForDifficulty(int cost, float multiplier) => (int)(5 * Math.Round(cost * multiplier / 5));
   ```
   Overloads take a `GameModel`, an `InGame`, or a `List<ModModel>` (the last reads the `GlobalCostModModel.multiplier`). Feed it **Medium** costs from `Game.instance.model`.
2. **The match GameModel already has the difficulty and MK applied** (MH wiki). So `InGame.instance.GetGameModel().GetTowerFromId(id).cost` should already be the difficulty price. Confirm this empirically (it is UNCONFIRMED whether rounding matches).
3. **Location and other discounts (Monkey Village, MK, etc.)** need the tower manager. CPT `CalculateCost` is the best open-source reference:
   ```csharp
   // CopyPasteTowers/CopyPasteTowersUtility.cs (doombubbles) — place cost
   ti.GetTowerDiscount(tower.towerModel, ref totalMult, ref totalChange, false);   // ti = sim.GetTowerInventory(owner)
   var areaDiscount      = tm.GetAreaDiscount(pos2);
   var zoneDiscount      = tm.GetZoneDiscount(towerModel, pos3, -1, 0, owner);
   var discountMult      = tm.GetDiscountMultiplier(zoneDiscount);
   total = RoundToNearestInt((1 - (areaDiscount + discountMult + totalMult)) * (towerModel.cost - totalChange), 5);
   // upgrade cost
   if (tm.GetFreeUpgrade(pos, tower, path, tier)) return 0;
   var upgradeMult = sim.GetSimulationBehaviorDiscount(tower, path, tier, areaDiscount + upgradeDiscountMult);
   cost = RoundToNearestInt(upgrade.cost * (1 - upgradeMult), 5);
   ```
4. **Simpler, if you only need the next upgrade's price:** `TowerToSimulation.GetUpgradeCost(path, tier, -1, isParagon)` (UU `UpgradeQueueing`, `TowerSelectionMenu_UpgradeTower` prefix). The other option is `towerManager.CanUpgradeTower(tower, path, tier, ownerId, ref cost)`, which returns both "can upgrade" and the cost (UU `UpgradeQueueing.OnUpdate`). **Recommended for `get_upgrade_options`.**
5. For a placement cost, no single confirmed helper exists. Either reproduce the CPT math or read the UI shop button. UNCONFIRMED.
6. Upgrade metadata: `GameModel.GetUpgrade(name)` → `UpgradeModel` (`.path`, `.tier` (0-based), `.cost`, `.xpCost`). `TowerModel.upgrades` → `UpgradePathModel` (`.upgrade` name, `.tower` next tower id). MH `TowerModelExt.GetUpgrade(path, tier)`, `GetAppliedUpgrades()`, and `IsUpgradeUnlocked(path, tier)` (= `Game.instance.GetBtd6Player().HasUpgrade(name)`, meaning account XP unlocks). BML README: "tier 0 = first upgrade, path 0 = top path".

---

## 3. Actions

All bridge actions are **queued**. They run when the simulation takes its input queue, and the callback (`Il2CppSystem.Action<bool>`) can fire on a later frame. BML measured this by recording `callbackFiredDuringCall`, `bridge.actions.Count` after the call, and then waiting up to 180 frames "until callback fired and queue empty" (BML `PlayerProbe.PlaceInto`). MH `ModTest` sets `bridge.IsImmediateMode = true` in tests so that actions run at once, and warns "CreateTowerAt action could not be immediately performed" when `bridge.actions.Count > 0`. **For the MCP API:** issue the call, then wait for the callback or for `bridge.actions.Count == 0` (with a timeout of a few frames) before reporting the result. Do **not** turn on `IsImmediateMode` in real games (UNCONFIRMED side effects).

### 3.1 Tower model lookup

- `GameModel.GetTowerFromId("DartMonkey-200")`, `GameModel.GetTowerWithName(name)`, `GameModel.GetTower(baseId, t1, t2, t3)` (MH wiki; MH `TowerDetailsModelExt`; CPT).
- **Gotcha (RR `Recorder.ModelFor`):** `GetTowerFromId("DartMonkey-000")` returns **null**. A base tower's model is named `"DartMonkey"`, so strip `-000`.
- BML looks the model up in the match model: `bridge.Model.towers.FirstOrDefault(t => t.name == "DartMonkey")`. **Prefer the match model** (`bridge.Model`) over `Game.instance.model`, because it carries the difficulty prices and MK.

### 3.2 Placement validity

```csharp
bridge.CanPlaceTowerAt(UnityEngine.Vector2 pos, TowerModel model, int inputId, ObjectId placementEntityId) // bool
bridge.QueryPlacementPosition(Vector2 pos, TowerModel model, int inputId, ObjectId id)  // .positionValid, .position (snapped)
sim.map.CanPlace(SMath.Vector2 at, TowerModel tm, Tower? tower, CanPlaceReturnData data) // lower level
```
- `CanPlaceTowerAt`: UU `Utilities/AutoNudge.cs` (`bridge.CanPlaceTowerAt(cursorWorld, inputManager.placementModel, bridge.GetInputId(), inputManager.placementEntityId)`), BML, RR. Pass `ObjectId.Invalid` when no tower is being moved.
- `QueryPlacementPosition`: BML `PlaceInto`. It may move ("snap") the requested point; BML logs `positionDelta`. Return the snapped position to Claude.
- `Map.CanPlace(...)`: GK `PlaceRandomTowers.cs`; MH patches `Map.CanPlace(Vector2 at, TowerModel tm, …)` in `Patches/Maps/Map_CanPlace.cs`.
- The placement check covers terrain and overlap. It does **not** check cash or inventory. Per RR's comment on `PlaceAt`, `CreateTowerAt` separately checks `TowerInventory.HasInventory(model)` (heroes not in the loadout and tower limits) and cash. Read inventory with MH `InGame.GetTowerInventory()` (= `sim.GetTowerInventory(inputId)`) and `.HasInventory(model)` (MH `ModTest`, RR).

### 3.3 Placing a tower

The current signature, from BML (a 12-argument call, game 57.4, 2026-10):

```csharp
// bloons-ML mod/BloonsMLMod/Player/PlayerProbe.cs
bridge.CreateTowerAt(inputId, pos /*UnityEngine.Vector2*/, model, ObjectId.Invalid, false /*isInstaTower*/,
    (Il2CppSystem.Action<bool>)(Action<bool>)(ok => { /* ok = placed */ }),
    false, false, false, -1, true, -1);
```

MH `Api/Testing/ModTest.CreateTowerAt` names some of these arguments: `ignoreInventoryChecks:`, `ignorePlacementChecks:`, `costOverride:`. TIM's old Harmony prefix names the earlier ones: `pos, tm, forTowerId, isInstaTower, callback, ignoreInventoryChecks, ignorePlacementChecks`. RR's sim-side `InputManager.CreateTowerAt` comment names `insta, ignoreInventoryChecks, ignorePlacementChecks, editor, -1, deductCash, -1`. **Best reading of the bridge overload:** `(int inputId, Vector2 pos, TowerModel tm, ObjectId forTowerId, bool isInstaTower, Action<bool> callback, bool ignoreInventoryChecks, bool ignorePlacementChecks, bool ?, int costOverride, bool deductCash?, int ?)`. **Parameters 9-12 are UNCONFIRMED.** Copy BML's values (`false, false, false, -1, true, -1`), which are the normal-play values (checks on, cash deducted), and check the parameter names in the interop assembly.

Notes:
- MH observes that "the ignoreInventoryChecks parameter doesn't actually do anything for the base method" (MH `ModTest.CreateTowerAt`). Irrelevant for us: we always keep the checks **on**.
- After the callback, find the new tower by diffing tower ids from before and after (BML, MH `ModTest`), then match by position (BML uses a 1e-3 tolerance, then the nearest tower).
- BML's test cases are good acceptance tests for us: exact coordinate, fractional coordinate, occupied spot, on track, not enough cash (`place_exact`, `place_fractional`, `place_occupied`, `place_on_track`, `place_no_cash`).
- **Don't use** `towerManager.CreateTower(...)` (TIM `btd6ai`, GK, RR's scenario setup). It skips cost and inventory, so it is a cheat path.
- **Insta Monkeys:** pass `isInstaTower = true` with the insta's model. Whether this consumes the profile's insta inventory correctly, and which model or `forTowerId` it needs, is **UNCONFIRMED**. The UI path is more likely correct: `InGame.instance.InputManager.EnterPlacementMode(model, Action<Vector2>, ObjectId)` and then `inputManager.CreatePlacementTower(pos)` (CPT `Paste()`). Investigate this further.

### 3.4 Upgrading (paths, crosspath rules, paragons)

```csharp
// MH ModTest / UU UpgradeQueueing / RR / BML
bridge.UpgradeTower(int inputId, ObjectId towerId, int path /*0..2*/, int ? /*0*/, Il2CppSystem.Action<bool> callback);
bridge.UpgradeTowerParagon(int inputId, ObjectId towerId, int ? /*0*/, Il2CppSystem.Action<bool> callback);
// pre-checks
float cost = 0; bool can = sim.towerManager.CanUpgradeTower(tower, path, tier, tower.PlayerOwnerId, ref cost);       // UU
bool canP = sim.towerManager.CanUpgradeTowerParagon(tower, bridge.GetInputId(), ref cost, 0);                       // RR
```
- The 4th argument is always `0` in all sources; its meaning is **UNCONFIRMED** (possibly a cost override or upgrade index).
- **Crosspath and lock rules:** let `CanUpgradeTower` decide. It covers the 5/2/0 rule, path locks, cash, and probably the XP unlock. To explain *why* an upgrade is refused, compute: `tiers` = `tower.towerModel.tiers`; the rule is at most two non-zero paths, and at most one path above tier 2. Account unlock: MH `TowerModel.IsUpgradeUnlocked(path, tier)`. Cash: compare `GetUpgradeCost` with the current cash. (The rule itself is common BTD6 knowledge, not taken from code.)
- **Paragon:** RR uses `path == 3` in its own spec to mean "buy paragon". It calls `CanUpgradeTowerParagon` and then `UpgradeTowerParagon`. Degree comes from `ParagonTower.investmentInfo` (`totalInvestment`), and `UpdateDegree()` recomputes it (CPT, RR). Paragon purchase **sacrifices all other towers of that type**. MCP should warn Claude, and could show the expected degree. Computing the degree in advance is UNCONFIRMED (look at UU `SacrificeHelper.cs`, which sums `t.worth`).
- `UpgradeTower_Impl` is patched by MH (`Patches/Sim/UnityToSimulation_UpgradeTower_Impl.cs`), which confirms that the method exists in the current build.
- The `TowerToSimulation.Upgrade(path, bool, int, callback)` overload used by TIM `btd6ai` is **old/UNCONFIRMED**.

### 3.5 Selling

```csharp
bridge.SellTower(int inputId, ObjectId towerId);                     // RR ("the sell button's call")
InGame.instance.SellTower(int inputId, TowerToSimulation tts);       // MH InGameExt/TowerExt.SellTower; UU QuickSell
TowerSelectionMenu.instance.Sell();                                   // UI path (CPT cut)
sim.SellTower(Tower t, int owner);                                    // sim-level (UU QuickSell multi-sell)
```
MH hook `OnTowerSold(Tower tower, float amount)` reports the sale amount. Use it to return the real refund (BML `BloonsMLMod.cs` uses it).

### 3.6 Targeting

- Sim-level and confirmed in current code: `tower.SetTargetType(TargetType tt)`, where `tt` must be **one of `tower.towerModel.targetTypes`**, matched by `.id` such as `"First"`, `"Last"`, `"Close"`, `"Strong"` (RR ~1237-1250; CPT `Tower_OnPlace` → `__instance.SetTargetType(targetType)`). TIM also uses `tower.SetNextTargetType()`.
- A bridge method (`ChangeTargetType` / `SetTargetType` on `UnityToSimulation`) is **UNCONFIRMED**: no current open-source mod I found calls one. Calling `Tower.SetTargetType` on the main thread between sim steps works in single player (RR, CPT). Coop sync is not a concern in our scope.
- Special targeting points (Mortar, Dartling, Sky-warden "TargetSelectedPoint"): RR mentions `TargetSelectedPoint` attacks set through a point in its spec. The API name is not confirmed, so treat it as a follow-up.

### 3.7 Abilities

```csharp
List<AbilityToSimulation> abs = InGame.instance.GetAbilities();          // MH: bridge.GetAllAbilities(bridge.GetInputId(), false)
var alts = bridge.GetAllAbilities(bridge.GetInputId(), true);            // RR: second arg true (meaning UNCONFIRMED, possibly include-hidden/all)
// each AbilityToSimulation: .ability (sim Ability), .model (AbilityModel, .name)
Ability ab = alts[k].ability;
if (ab.IsReady(false) && ab.CanUseAbility()) ab.Activate(false);         // RR "ability_auto": normal use respecting cooldown
// ab.Activate(true) = forced, ignores cooldown → DO NOT expose
ab.tower (owning Tower), ab.Id, ab.CooldownRemaining, ab.activationsThisGame, ab.IsActive  // RR
```
- Targeted abilities (Chinook redeploy, Overclock, Door Gunner, Blood Sacrifice, etc.): `bridge.ApplyAbilityCustomInputData(inputId, tower.Id, ab.Id, CustomInputData{ objectIdValue = targetTowerId, vector2Value = SMath.Vector2 point })` (RR ~3344-3377). RR's comments say `Ability.GetCustomInputData` gives the valid target towers, and that the result can only be read one frame later.
- A `bridge.ActivateAbility(...)` method exists (RR lists "ActivateAbility" among queued bridge actions), but I found **no call site with its signature**. UNCONFIRMED. `Ability.Activate(false)` behind an `IsReady && CanUseAbility` guard is the confirmed path.
- MH hook `OnAbilityCast(Ability ability)`.

### 3.8 Powers, Geraldo, Corvus

- Powers: `bridge.ActivatePower(inputId, UnityEngine.Vector2 pos, PowerModel model)` with `Game.instance.model.GetPowerWithId(id)` (RR ~3449-3458). Whether this consumes the owned power count from the profile, as the UI does, is **UNCONFIRMED**. Compare it with the UI flow.
  > **Cross-check (synthesis pass).** Doc 03 §3.3 documents the vanilla UI flow: `InputManager.PrimePower(button, model)`, then `TryPlace()`, with `UnityToSimulation.CheckPowerLocation` to validate. It also warns that `simulation.powerManager.Activate(...)` skips consumption. Use the UI flow by default. Use `bridge.ActivatePower` only if a runtime test shows that it decrements `Btd6Player.GetPowerData(id).Quantity` exactly once. The same reasoning applies to the Insta Monkey note in §3.3: prefer the `PrimeInsta` UI path (doc 03 §4.2), because that is where `Btd6Player.ConsumeInstaTower` runs.
- Geraldo's shop: `bridge.PurchaseGeraldoItem(inputId, Vector2 pos, GeraldoItemModel model)`, with the models in `Game.instance.model.geraldoItemModels` (`.name`) (RR ~3462-3484).
- Corvus: mana is `sim.GetCorvusManager(tower.owner)` → `CorvusManager` (RR ~3808-3816, `availableMana`). The spellbook actions are **UNCONFIRMED**; they need their own research.
- Rosalia: the `RosaliaMovement` tower behaviour exists (RR ~3924). Her panel actions are **UNCONFIRMED**.

### 3.9 Starting rounds, fast forward, auto-start

```csharp
bridge.StartRound();                 // TIM btd6ai/chaos_mod; RR (many: after SetRound, freeplay, restart)
sim.StartRound();                    // GK SendNextRounds; TIM racemod (sim-level)
TimeManager.FastForwardActive = b;   // UU UnFastForwardOnDanger; RR
bridge.SetAutoPlay(b);               // UU BetterAutoStart (+ profile inGameSettings.autoPlay to persist)
```
- `bridge.StartRound()` while a round is already active sends the next round early, as the Go button does (TIM `chaos_mod` calls it repeatedly). Guard it with `bridge.AreRoundsActive()` if "start" should only work between rounds.
- `bridge.SetRound(int, bool)` / `spawner.SetRound` are cheats. **Do not expose them.**
- Restart: `bridge.Restart()` (TIM `btd6ai`). `InGame.Restart` is hooked by MH `OnRestart` (`Patches/InGame/InGame_Restart.cs`). Quit to menu: `InGame.instance.ReturnToMainMenu()` (coroutine, MH `ModTest.EnsureOnMainMenuWithNoPopUps`), or `InGame.Quit` (MH `OnMatchEnd`).
- After defeat: on the `DefeatScreen`, `RunContinue` / `RunRestart` are the button handlers (RR comment ~416). Continue costs Monkey Money; that is a purchase, so ask first. After victory: `VictoryScreen.FreeplayClick` (RR comment ~217). These names come from RR comments, not from confirmed calls; check the interop.

---

## 4. Map geometry and coordinates

### 4.1 Coordinate system

- Every bridge and sim API takes **simulation coordinates** (`UnityEngine.Vector2` or `Il2CppAssets.Scripts.Simulation.SMath.Vector2/3`, using x and y).
- **Origin at the map centre. x points right. y increases downward on screen.** The playable rectangle (`areas[0]`, `AreaModel_BaseArea`) is **x −150…150, y −116…116** (BML `mod/README.md` §"Koordinaten"). This agrees with MH's commented-out `GetMapDimensions`: `topLeft = (-149.9228, -115.2562)`, `bottomRight = (150.0713, 115.4701)` (MH `InGameExt.cs`). Negative y at the top-left confirms that +y is down.
- Paths start and end **outside** that rectangle. Example: Monkey Meadow (`Tutorial`) runs from (−333.6, −18.9) to (−17.9, 315.1), with 682 points (BML README).
- Engine-wide bounds: `Il2CppAssets.Scripts.Constants.worldXMin/worldXMax/worldZMin/worldZMax` (RR `DumpMap`). The name "Z" suggests that sim y maps to Unity world **z**. I could not confirm the exact Unity transform (sign and height axis).
- Sample placements on Monkey Meadow land from BML: (−35, 39), (−35.37, 59.81), (105, −41), (60, 60), (60, 80). An on-track example: (−100, −18.9).

### 4.2 Paths

- Model: `MapModel.paths[i].points[]` → `PointInfo` (`.point.x/y/z`, `.distance`, `.bloonSpeedMultiplier`, `.bloonsInvulnerable`, `.moabsInvulnerable`, `.bloonScale`, `.disablePathTargeting`, `.moabScale`) (RR `DumpMap`; TIM `btd6ai` `InitMap` patch: `map.paths[0].points`).
- Runtime: `sim.map.pathManager.paths` → `Path` (`.def.pathId`, `.def.points`, `.isActive`, `.isHidden`, `.spawnDist`, `.leakDist`, `.segments[]`) (RR `DumpMap`). Some maps switch paths during a game (`isActive`), so report the active ones.
- Hook to capture the MapModel: MH `OnMapModelLoaded(ref MapModel)` or `OnNewGameModel(GameModel, MapModel)` (BML `MapDumper`).

### 4.3 Areas (placement zones and blockers)

- Runtime: `sim.map.areas[k].areaModel` → `AreaModel` (`.name`, `.type` (`AreaType`), `.polygon.points[]`, `.isBlocker`, `.height`, `.isDisabled`, `.prohibitTrackPlacement`) plus `areas[k].isActive` (RR `DumpMap`).
- `AreaType` values seen in code: `land`, `water`, `track`, `unplaceable`, `ice` (= 4), `waterMermonkey` (= 6) (TIM `custom_maps_v2/Maps/*.cs`; RR `UiCanDrop`). Do not hard-code the full enum; read it from the interop.
- `Map.GetAreaAtPoint(Vector2)` → area (GK `PlaceRandomTowers`).
- `Map.IsPointOnMap(point, 0f)` (RR).
- To check a single spot, prefer `bridge.CanPlaceTowerAt` (§3.2) over our own polygon tests. The polygons are useful for drawing the overlay and for giving Claude a summary of the map.

### 4.4 World ↔ screen (for the screenshot grid)

- Screen → sim: `InGame.instance.GetWorldFromPointer(UnityEngine.Vector2 screenPos)` returns sim coordinates that can go straight into `CanPlaceTowerAt` (UU `AutoNudge.cs`). The UI `InputManager.cursorPositionWorld` / `CursorPositionWorld` give the cursor's sim position (UU `TowerSelecting.cs`; MH `Patches/InputManagers/InputManager_Update.cs`).
- Sim → screen: no confirmed helper. Two options:
  1. **Recommended:** at screenshot time, call `GetWorldFromPointer` at the screen corners and a few interior points, then fit an affine transform. The in-game camera is orthographic: TIM `freecam` changes `sceneCamera.orthographicSize`, and RR's notes say the camera is orthographic. An affine fit is therefore exact unless a mod tilts the camera. Invert it to draw grid lines.
  2. `SMath.Vector3.ToUnity()` (MH `BloonExt.CreateBloonToSim` and `Map_CanPlace` use `ToUnity()`), then `InGame.instance.sceneCamera.WorldToScreenPoint(...)`. The axis convention of `ToUnity()` (whether y becomes −z or z) is **UNCONFIRMED**, so calibrate it against option 1.
- RR notes that BTD6 tags no camera `MainCamera` (`Camera.main` is null), but MH sets the tag in `InGame_StartMatch`. Use `InGame.instance.sceneCamera` explicitly.

---

## 5. Validation helpers that BTD6 mods use and we should reuse

- MH `InGame.IsInGame()` (= `GetSimulation() != null`).
- UU guard: `if (!InGame.instance || InGame.Bridge == null || InGame.instance.ReviewMapMode || InGame.Bridge.IsSpectatorMode) return;`.
- BML `Alive()`: compares `sim.Pointer` with the simulation that was captured when the action started, which detects a restart or quit in the middle of an action. Reuse this idea for long waits.

---

## 6. Events for `wait_for_round_end` / defeat / victory

MH `BloonsTD6Mod` virtual hooks (MH `BloonsTD6Mod.cs`) and the patches behind them:

| Hook | Patched method | File |
|---|---|---|
| `OnRoundStart()` | postfix `Simulation.RoundStart` | `Patches/Sim/Simulation_RoundStart.cs` |
| `OnRoundEnd()` | postfix `Simulation.RoundEnd` (the doc comment says "Simulation.OnRoundEnd") | `Patches/Sim/Simulation_RoundEnd.cs` |
| `OnDefeat()` | postfix `UnityToSimulation.Lose` | `Patches/Sim/UnityToSimulation_Lose.cs` |
| `OnVictory()` | postfix `InGame.OnVictory` | `Patches/InGame/InGame_OnVictory.cs` |
| `OnMatchStart()` | postfix `InGame.StartMatch` | `Patches/InGame/InGame_StartMatch.cs` |
| `OnRestart()` | `InGame.Restart` | `Patches/InGame/InGame_Restart.cs` |
| `OnMatchEnd()` | `InGame.Quit` (back to menu) | `Patches/InGame/InGame_Quit.cs` |
| `OnMainMenu()`, `OnInGameLoaded(InGame)` | — | `BloonsTD6Mod.cs` |
| `OnTowerPlaced/Upgraded/Sold/Destroyed/Selected`, `OnAbilityCast`, `OnCashAdded/Removed`, `PreBloonLeaked/PostBloonLeaked`, `OnBloonCreated` | various | `BloonsTD6Mod.cs` |

- `Simulation.RoundEnd` has an `int round` parameter (UU `BetterAutoStart` prefix signature `Prefix(Simulation __instance, int round)`).
- TIM's comment says `OnVictory` "doesn't work in challenge editor". BML uses `OnRoundStart`, `OnRoundEnd`, `OnMatchEnd`, `OnRestart`, and `OnMainMenu` to reset state.
- A per-sim-step hook is available too: a Harmony postfix on `Simulation.Simulate` (UU `UnFastForwardOnDanger`, BML, RR).

**Recommended `wait_for_round_end`:** keep a `TaskCompletionSource` per waiter. Complete it from `OnRoundEnd` (result: round = `GetCurrentRound()+1`, cash, lives), `OnDefeat` (defeat), `OnVictory` (victory), or `OnMatchEnd`/`OnRestart` (cancelled). As a fallback, poll `bridge.AreRoundsActive()` and `sim.Health <= 0` each `OnUpdate`. With auto-start on, the next round starts right away, so record round transitions instead of relying only on "rounds not active".

---

## 7. Things to deliberately not expose (progression or cheat paths seen in the sources)

`InGame.AddCash/SetCash/AddHealth/SetHealth/SetMaxHealth`, `bridge.SetCash`, `sim.health.Value = …`, `bridge.SetRound`, `spawner.SetRound`, `SpawnBloons`, `towerManager.CreateTower`, `CreateTowerAt(... ignoreInventoryChecks/ignorePlacementChecks: true, costOverride)`, `Ability.Activate(true)`, `Hero.UpgradeToLevel`, `IsImmediateMode`, and writing `ParagonTower.investmentInfo`. Every one of these appears in the sources above for testing or cheat mods. None belongs in an API that plays the game the normal way.

Also note RR's finding (comment ~2729): `InGame.OnVictory` grants rewards (map completion, Monkey Money, XP). That is normal play and fine for us. Do **not** block it the way RR does.

---

## Open questions

1. **Signature of `UnityToSimulation.CreateTowerAt`:** what are the 9th-12th parameters (BML passes `false, -1, true, -1`)? Check the names in the generated `Assembly-CSharp.dll` interop before writing code.
2. **Insta Monkey placement:** does `CreateTowerAt(..., isInstaTower: true, ...)` remove the insta from the profile as the UI does, and which model or `forTowerId` does it expect? Or should we drive the UI's `InputManager.EnterPlacementMode` / `CreatePlacementTower` path?
3. **Powers:** does `bridge.ActivatePower` decrement the owned power count? Are track powers (road spikes, glue trap) placed with the same call?
4. **Targeting through the bridge:** is there a `UnityToSimulation` targeting method? If not, is calling `Tower.SetTargetType` directly safe with saving and replays? What API sets a Mortar/Dartling target point?
5. **`bridge.ActivateAbility` signature**, compared with the confirmed `Ability.IsReady(false) && CanUseAbility()` → `Activate(false)`.
6. **Meaning of the 4th argument of `UpgradeTower` and the 3rd of `UpgradeTowerParagon`** (always `0` in the sources), and of `GetAllAbilities(inputId, bool)`.
7. **Sell value:** is there a public getter (e.g. on `TowerToSimulation` or `TowerManager`), or must we use `worth × sellMultiplier` (with special cases such as Monkey Village or MK bonuses)?
8. **Placement cost with discounts:** is there a single helper, or do we port CPT's `CalculateCost` math?
9. **Sim → Unity axis convention** of `SMath.Vector3.ToUnity()`. Does the affine fit through `GetWorldFromPointer` hold on every map (including maps with camera tilt, or mods that change the camera)?
10. **Is there a "game over" flag** on `Simulation`/`InGame` (e.g. `gameLost`/`gameWon`)? Until one is found, use the hooks plus `Health <= 0`.
11. **Defeat and victory screen buttons** (`DefeatScreen.RunContinue/RunRestart`, `VictoryScreen.FreeplayClick`): confirm the names as public interop methods. Continue costs Monkey Money, so the MCP must confirm it as a purchase.
12. **Hero panels** (Geraldo is confirmed with `PurchaseGeraldoItem`; the Corvus spellbook and Rosalia controls are not). These need a dedicated research pass.
13. **`bridge.SetFastForward`** (TIM, old) compared with `TimeManager.FastForwardActive`. Does setting the static flag also update the Go/FF button visuals (`GoFastForwardToggle`)? It is probably fine, but needs a check.
