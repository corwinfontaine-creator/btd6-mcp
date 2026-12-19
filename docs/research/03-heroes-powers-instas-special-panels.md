# 03 — Heroes, powers, insta-monkeys and hero-specific panels (BTD6 v58, IL2CPP)

Research for `btd6-mcp`: how a MelonLoader + BTD6 Mod Helper mod can read and drive heroes, powers, insta-monkeys, and the special hero panels (Geraldo's shop, Corvus's spellbook, Rosalia, Etienne and others), plus the full list of tower ids and which towers have paragons.

**How this was researched.** I did not decompile or copy any game code. Everything below comes from:

- **Mod Helper source:** `gurrenm3/BTD-Mod-Helper` @ `1ba9e4ef` (2026-12-15).
- **Mod Helper game-data export:** `Btd6ModHelper/btd6-game-data` @ `ecbe17b39e`. This is JSON exported by Mod Helper's "Export Game Data" button, committed as "58.1" on 2026-12-04.
- **doombubbles' open-source mods, updated for v58:**
  - `AbilityChoice` @ `62d6d448` (2026-12-01; its CHANGELOG says "Fixed for BTD6 v58")
  - `UsefulUtilities` @ `505430fd` (2026-12-01)
  - `TacticalTweaks` @ `66bd9f3` (2026-12-16)
  - `BuffsInShop` @ `9fc63b6` (2026-12-01)
  - `PowersInShop` @ `7a89bbbd` (2026-08-06)
  - `InstaMonkeyRework` @ `1563930f` (2026-06-29)
  - `CopyPasteTowers` @ `2a29416` (2026-06-29)
  - `HeroXpScale` @ `1d9db369` (2026-06-29)

**Naming.** In-game namespaces are written with the Il2CppInterop `Il2Cpp` prefix, for example `Il2CppAssets.Scripts...`. Member names are the ones these mods compile against. They hold for the v58-era builds, but Ninja Kiwi does rename things between updates, so re-check against the local v58.2 build at runtime (see Open questions).

Legend: **CONFIRMED** = seen being called or read in mod source (or present in the v58.1 export). **UNCONFIRMED** = inferred, needs a runtime check.

---

## 1. Tower ids (`TowerType` constants) and paragons

### 1.1 Base ids by tower set

`Il2CppAssets.Scripts.Models.TowerSets.TowerType` is a game class that holds string constants (for example `TowerType.DartMonkey`). Mod Helper also uses `TowerType.towers`, a `string[]` of the shop towers, which it edits when it adds custom towers ([ModTower.cs#L412](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Api/Towers/ModTower.cs#L412), [GameModelExt.cs#L164](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Extensions/ModelExtensions/GameModelExt.cs#L164)).

The `baseId` and `towerSet` values below come from each base `TowerModel` in the v58.1 export (`Towers/<id>/<id>.json` in [btd6-game-data](https://github.com/Btd6ModHelper/btd6-game-data/tree/ecbe17b39e/Towers)). `towerSet` is a flags enum: Primary=1, Military=2, Magic=4, Support=8, Hero=16.

| Set | Base ids (exact strings) |
|---|---|
| Primary (1) | `DartMonkey`, `BoomerangMonkey`, `BombShooter`, `TackShooter`, `IceMonkey`, `GlueGunner`, `Desperado` |
| Military (2) | `SniperMonkey`, `MonkeySub`, `MonkeyBuccaneer`, `MonkeyAce`, `HeliPilot`, `MortarMonkey`, `DartlingGunner` |
| Magic (4) | `WizardMonkey`, `SuperMonkey`, `NinjaMonkey`, `Alchemist`, `Druid`, `Mermonkey`, `Skywarden` |
| Support (8) | `BananaFarm`, `SpikeFactory`, `MonkeyVillage`, `EngineerMonkey`, `BeastHandler`, `Bloonscrapper` |
| Hero (16) | `Quincy`, `Gwendolin`, `StrikerJones`, `ObynGreenfoot`, `Geraldo`, `Corvus`, `Rosalia`, `CaptainChurchill`, `Benjamin`, `PatFusty`, `Ezili`, `Adora`, `Etienne`, `Sauda`, `AdmiralBrickell`, `Psi`, `Silas`, `DanDMonke` |

Notes:

- **New towers.** `Desperado`, `Mermonkey`, `BeastHandler` and `Skywarden` appear as `TowerType.<X>` constants in v58-era mod code: `BuffsInShop/Buff/TakeAim.cs`, `Echosense.cs`, `ThundersDecree.cs` and `TacticalTweaks/Tweaks/BeastHandlerLoneT5.cs`.
- **Bloonscrapper.** Its upgrades are "Suckier", "Heavy Duty Suction", "Xenofitted Bloonchipper" and so on ([UpgradeType.cs#L414](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Api/Enums/UpgradeType.cs#L414)). The AbilityChoice v58 CHANGELOG also names it ("Ability Choices for Bloonscrapper will be added in a later update"). I did not see a `TowerType.Bloonscrapper` constant used anywhere, so that constant name is **UNCONFIRMED**. The string `"Bloonscrapper"` itself is confirmed by the export.
- **Hero count.** 18 heroes, including `Silas` and `DanDMonke`. Hero upgrade names follow the pattern `"<HeroId> Upgrade N"` for newer heroes (for example `"Corvus Upgrade 2"`, `"DanDMonke Upgrade 2"`) and have named upgrades for the older ones ([UpgradeType.cs](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Api/Enums/UpgradeType.cs)).
- **Build the list at runtime.** Don't hardcode this table. Enumerate `Game.instance.model.towerSet` (shop `TowerDetailsModel`s; filter with `.Is<ShopTowerDetailsModel>()` as in [RandomInstaMonkeyLoot_Convert.cs](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Patches/Player/RandomInstaMonkeyLoot_Convert.cs)) and `Game.instance.model.heroSet` (cast to `HeroDetailsModel`, which has `towerId` and `towerIndex`; see [UsefulUtilities InGameHeroSwitch.cs](https://github.com/doombubbles/UsefulUtilities/blob/505430fdc286c4617d8295a15b4a47a42b36b90b/Utilities/InGameHeroSwitch.cs)). Both are wrapped by `GameExt.GetTowerDetailModels()` and `GetHeroDetailModels()` ([GameExt.cs#L262-L270](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Extensions/GameExt.cs)).
- **Not shop towers.** The export also holds sub-towers and power or item towers: `Sentry*`, `UAV`, `UCAV`, `Phoenix`, `ShootyTurret`, `CreepyIdol`, `GenieBottle`, `ParagonPowerTotem`, `BananaFarmerPro`, `TechBotPrime`, `PortableLakePro`, `SuperMonkeyBeacon`, `MonkeyBoostPro`, `Sheriff`, `Marine` and others. Filter these out.

### 1.2 Paragons

Towers with a `<BaseId>-Paragon.json` in the v58.1 export: `DartMonkey`, `BoomerangMonkey`, `BombShooter`, `TackShooter`, `IceMonkey`, `SniperMonkey`, `MonkeySub`, `MonkeyBuccaneer`, `MonkeyAce`, `WizardMonkey`, `NinjaMonkey`, `Druid`, `SpikeFactory`, `EngineerMonkey` (14 in total).

- **Naming.** The paragon TowerModel is named `"<BaseId>-Paragon"`. The upgrade name is `"<BaseId> Paragon"` (for example `UpgradeType.DartmonkeyParagon = "DartMonkey Paragon"`, [UpgradeType.cs#L24](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Api/Enums/UpgradeType.cs#L24)). `"Sentry Paragon"` is the Engineer paragon's sub-tower, not a buyable paragon.
- **No paragon in v58.1:** Glue, Heli, Mortar, Dartling, Super, Alchemist, Mermonkey, Skywarden, Desperado, Banana Farm, Village, Beast Handler, Bloonscrapper.
- **Runtime fields.** At runtime a paragon has `tower.towerModel.isParagon` and the sim behavior `ParagonTower` (`investmentInfo`, `UpdateDegree()`, `Finish()`). The upgrade call is `UnityToSimulation.UpgradeTowerParagon` (used in [CopyPasteTowers](https://github.com/doombubbles/CopyPasteTowers/blob/2a29416/CopyPasteTowersUtility.cs) and elsewhere). Upgrading itself is covered in doc 02.

---

## 2. Heroes

### 2.1 Choosing the hero for a match (menu side)

- **Selected hero.** The profile field `ProfileModel.primaryHero` (a string hero id) is the hero chosen in the Heroes screen. Mod Helper reads and writes it when cleaning profiles: `profile.primaryHero = "Quincy"` ([ProfileManagement.cs#L92-L97](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Api/Internal/ProfileManagement.cs)). The profile is `Game.instance.GetPlayerProfile()` or `Game.Player.Data` ([UsefulUtilities ClearAlerts.cs](https://github.com/doombubbles/UsefulUtilities/blob/505430fdc286c4617d8295a15b4a47a42b36b90b/Utilities/ClearAlerts.cs)).
- **Unlocked heroes.** `ProfileModel.unlockedHeroes` is a hash set of hero ids (same file, and [InGameHeroSwitch.cs](https://github.com/doombubbles/UsefulUtilities/blob/505430fdc286c4617d8295a15b4a47a42b36b90b/Utilities/InGameHeroSwitch.cs)). Read it for the read-only account data.
- **Saved games keep their own hero.** It is stored at `profile.savedMaps[mapName].players[playerId].hero` ([ProfileManagement.cs](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Api/Internal/ProfileManagement.cs)). "Continue save" uses the hero that is in the save.
- **Hero select screen.** The UI class is `HeroUpgradeDetails`, with `BindHeroDetails(string heroIdToUse)` and `heroUpgrades[]` ([HeroUpgradeDetails_BindDetails.cs](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Patches/UI/HeroUpgradeDetails_BindDetails.cs)). The in-game hero info screen is `HeroInGameScreen` (`heroId`, `heroUpgrades`) ([HeroInGameScreen_Open.cs](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Patches/UI/HeroInGameScreen_Open.cs)).
- **Recommendation.** Select the hero by driving the `HeroUpgradeDetails` "select" button, which is the normal flow. The simpler alternative is to set `primaryHero` to an id in `unlockedHeroes` and then save. Writing `primaryHero` is a cosmetic or selection change, not a progression change, but **UNCONFIRMED**: whether the game needs extra side effects such as a save, `Btd6Player.Save()` or UI refresh events. `Btd6Player.Save` and `SaveNow` exist; Mod Helper patches them ([Patches/Player/Btd6Player_Save.cs](https://github.com/gurrenm3/BTD-Mod-Helper/tree/1ba9e4ef/BloonsTD6%20Mod%20Helper/Patches/Player)).

### 2.2 The hero inside a match

- **Current hero for the local player.** `InGame.Bridge.players[InGame.Bridge.GetInputId()].hero`. The InGameHeroSwitch mod reads and writes it ([InGameHeroSwitch.cs](https://github.com/doombubbles/UsefulUtilities/blob/505430fdc286c4617d8295a15b4a47a42b36b90b/Utilities/InGameHeroSwitch.cs)). Our MCP should **read** it only. Changing the hero mid-match is what that mod does; it is not a vanilla action.
- **Hero limit.** The limit is enforced through `TowerInventory`. The per-match inventory is `InGame.instance.GetTowerInventory()`, which is `bridge.simulation.GetTowerInventory(inputId)` ([InGameExt.cs](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Extensions/InGameExt.cs)). `towerInventory.towerMaxes[heroId]` is 1 for the selected hero and 0 for the others, and `GetTowerInventoryRemaining(heroTowerModel)` reports whether the hero is still placeable (InGameHeroSwitch `ResetInventory`).
- **Daily challenge restrictions.** `InGameData.CurrentGame?.dcModel?.towers` holds entries with `isHero`, `tower` and `max`. The special value `DailyChallengeModel.CHOSENPRIMARYHERO` means "use the player's chosen hero" (InGameHeroSwitch `IsHeroAllowed`).
- **Placing the hero.** Same path as any tower (doc 02). Use the hero's base `TowerModel` from `InGame.Bridge.Model.GetTowerWithName(heroId)`, call `InputManager.EnterPlacementMode(...)` then `CreatePlacementTower(pos)`, or use `UnityToSimulation.CreateTowerAt(...)` (§3.3). A second placement fails the inventory check.
- **Level and XP.**
  - **Level-up cost.** `TowerToSimulation.hero.level` and `TowerToSimulation.hero.costToLevelUp` ([TacticalTweaks HeroBoostDebt.cs](https://github.com/doombubbles/TacticalTweaks/blob/66bd9f3/Tweaks/HeroBoostDebt.cs)). Expose these as read-only state.
  - **XP total.** The sim behavior is `Il2CppAssets.Scripts.Simulation.Towers.Behaviors.Hero`, reached with `tower.entity.GetBehavior<Hero>()`, and it has `AddXp(float)` ([AbilityChoice BloodSacrifice.cs](https://github.com/doombubbles/AbilityChoice/blob/62d6d4481e955ec3964abb1bec77508a9406b424/AbilityChoices/Hero/Adora/BloodSacrifice.cs)). The field that holds the current XP total is **UNCONFIRMED** (probably `xp`). **Never call `AddXp`**, because it is a cheat.
  - **XP per level.** Each level's XP requirement is `UpgradeModel.xpCost` for the hero's level upgrades. `GameModel.GetHeroWithNameAndLevel(heroId, level)`, `TowerModel.GetAppliedUpgrades()` and `HeroModel.xpScale` are confirmed in [HeroXpScaleMod.cs](https://github.com/doombubbles/HeroXpScale/blob/1d9db36974646d61c723b35d9164f84ae78275b5/HeroXpScaleMod.cs). The v58.1 export shows `HeroModel {xpScale, costPerXpToLevel}` for every hero.
  - **Buying a level with cash.** This is the normal "pay to level" button in the hero's upgrade panel: `UnityToSimulation.UpgradeHeroToLevel(inputId, towerId, Action<bool> callback, targetLevel)` ([HeroBoostDebt.cs](https://github.com/doombubbles/TacticalTweaks/blob/66bd9f3/Tweaks/HeroBoostDebt.cs)). **UNCONFIRMED**: whether `UpgradeHeroToLevel` charges in-game cash or skips payment. HeroBoostDebt uses it while charging the cost itself through a loan behavior.
  - **Hero Boost (Monkey Money).** `TowerSelectionMenu.OnHeroBoosterButtonClicked` and `UpdateHeroBooster`. It spends Monkey Money in a match, so treat it like a power purchase and gate it behind confirmation.
- **Profile-wide XP.** `profile.towerXp` is a `Dictionary<string, KonFuze_NoShuffle>` of monkey XP per tower ([ProfileManagement.cs#L51](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Api/Internal/ProfileManagement.cs)). `analyticsKonFuze.heroLevelsByName` and `heroesPlacedByName` are analytics counters. All of these are read-only for us.

---

## 3. Powers

### 3.1 Model data

- **`PowerModel`** (`Il2CppAssets.Scripts.Models.Powers.PowerModel`). Fields from the v58.1 export ([Powers/MonkeyBoost.json](https://github.com/Btd6ModHelper/btd6-game-data/blob/ecbe17b39e/Powers/MonkeyBoost.json)): `name`/`PowerId`, `cost` (Monkey Money price), `canBeActivatedBetweenRounds`, `tower` (null for instant powers, a TowerModel for placeable ones), `behaviors`, `isDisabledByGameMode`, `isHidden`, `availableInMode` (for example `"Frontier"`), `quantity`, `alwaysPlaceAtScreenCentre`, `IsPowerPro`, `CanBePurchasedWithMM`.
- **Lookups.** `GameModel.GetPowerWithId(name)` is a game method, used by [PowersInShop ModInstantPower.cs](https://github.com/doombubbles/PowersInShop/blob/7a89bbbdb229de8645389bbeb3d6db4fd1ed90ef/ModInstantPower.cs). `gameModel.powers` is the full list ([GameModelExporter.cs](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Api/Helpers/GameModelExporter.cs)). `gameModel.powerSet` is `PowerDetailsModel[]` (`GameExt.GetPowerDetailModels`). Power Pro uses `GetPowerProModel(name)` and `GetPowerProUpgrade(...)` ([ModPowerTowerPro.cs](https://github.com/doombubbles/PowersInShop/blob/7a89bbbdb229de8645389bbeb3d6db4fd1ed90ef/ModPowerTowerPro.cs)).
- **Power ids in v58.1** ([Powers/](https://github.com/Btd6ModHelper/btd6-game-data/tree/ecbe17b39e/Powers)).
  - **Instant (no tower):** `CamoTrap`, `CashDrop`, `DartTime`, `GlueTrap`, `MoabMine`, `MonkeyBoost`, `RoadSpikes`, `SuperMonkeyStorm`, `Thrive`.
  - **Placeable (have a `tower`):** `BananaFarmer`, `CaveMonkey`, `EnergisingTotem`, `Pontoon`, `PortableLake`, `TechBot`.
  - **Power Pro (placeable):** `BananaFarmerProPower`, `MonkeyBoostProPower`, `PortableLakeProPower`, `SuperMonkeyBeaconPower`, `TechBotPrimePower`.
  - **Frontier mode only:** `HealthPotion`, `StaminaPotion`.
  - **Event or cosmetic (cost 0 or `isHidden`):** `BattleCat`, `SheRa`, `Skeletor`, `SwordOfPower`, `DungeonStatue`, `SpookyCreature`.
- **Between rounds.** `canBeActivatedBetweenRounds` is false for `CashDrop`, `DartTime`, `MonkeyBoost`, `SuperMonkeyStorm` and `Thrive`. PowersInShop checks `TimeManager.inBetweenRounds && !PowerModel.canBeActivatedBetweenRounds`.

### 3.2 Owned power counts (read-only)

- **Owned counts.** `ProfileModel.powersData` is a dictionary keyed by power name, for example `profile.powersData[powerSelectButton.powerModel.name]` ([ClearAlerts.cs](https://github.com/doombubbles/UsefulUtilities/blob/505430fdc286c4617d8295a15b4a47a42b36b90b/Utilities/ClearAlerts.cs)). Its values have `isNew`. The field that holds the owned count is **UNCONFIRMED**, likely `quantity`. Check it with UnityExplorer.
- **Per-match inventory.** `Simulation.powerInventories[owner]` is a `PowerInventory` with `powerCounts[name]` and `powerMaxes[name]`. It is filled by `Simulation.StockStandardPowerInventory(PowerInventory)` ([PowersInShop Patches/InventoryPatches.cs](https://github.com/doombubbles/PowersInShop/blob/7a89bbbdb229de8645389bbeb3d6db4fd1ed90ef/Patches/InventoryPatches.cs)). This covers per-match limits such as challenge restrictions.

### 3.3 Using a power in a match

Real flow, preferred because it consumes the owned power and applies every rule:

1. **Open the menu (optional, only needed for visuals).** Reach the right menu with `InGame.instance.playerContexts.First().rightMenu.ShowPowersMenu()`. The menu itself is `playerContexts.First().powersMenu`, cast to `PowersMenu` ([InstaMonkeyReworkMod.cs](https://github.com/doombubbles/InstaMonkeyRework/blob/1563930f9e911f256be3a0fe626e8c4b417c644c/InstaMonkeyReworkMod.cs)). Hotkeys map to `StandardPowerButton`s through `Hotkeys.powerHotkeys[i].standardPowerButton.powerModel` ([PowersInShop GamePatches.cs](https://github.com/doombubbles/PowersInShop/blob/7a89bbbdb229de8645389bbeb3d6db4fd1ed90ef/Patches/GamePatches.cs)).
2. **Enter power mode.** `InputManager.PrimePower(powerButton, powerModel)`. The `InputManager` is `InGame.instance.InputManager`, a Mod Helper extension property that returns `playerContexts.FirstOrDefault().inputManager` ([InGameExt.cs](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Extensions/InGameExt.cs)). State lives in `inputManager.inPowerMode`, `powerButton` and `powerModel`, and `ExitPowerMode()` leaves the mode. All of these are confirmed in [UsefulUtilities MultiPlace.cs](https://github.com/doombubbles/UsefulUtilities/blob/505430fdc286c4617d8295a15b4a47a42b36b90b/Utilities/MultiPlace.cs).
3. **Commit at a world position.** The game places at `inputManager.CursorPositionWorld` (a `Vector2` in world coordinates) when `InputManager.TryPlace()` runs (Mod Helper [InputManager_TryPlace.cs](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Patches/InputManagers/InputManager_TryPlace.cs) reads `__instance.CursorPositionWorld` inside `TryPlace`). To place at an arbitrary coordinate without moving the mouse, either:
   - (a) temporarily Harmony-postfix the `CursorPositionWorld` getter or set the `cursorPositionWorld` field (read in [TowerSelecting.cs](https://github.com/doombubbles/UsefulUtilities/blob/505430fdc286c4617d8295a15b4a47a42b36b90b/Utilities/TowerSelecting.cs)), then call `TryPlace()`; or
   - (b) for power towers, use `InputManager.CreatePlacementTower(Vector2 pos)`, which takes the position explicitly. It places `inputManager.placementModel` ([PowersInShop GamePatches.cs](https://github.com/doombubbles/PowersInShop/blob/7a89bbbdb229de8645389bbeb3d6db4fd1ed90ef/Patches/GamePatches.cs), [CopyPasteTowers](https://github.com/doombubbles/CopyPasteTowers/blob/2a29416/CopyPasteTowersUtility.cs)).

   **UNCONFIRMED**: which of these consumes the owned power exactly once. Option (a) follows the vanilla click path most closely.
4. **Validate first.** `UnityToSimulation.CheckPowerLocation(Vector2 at, PowerModel)` ([ModInstantPower.cs](https://github.com/doombubbles/PowersInShop/blob/7a89bbbdb229de8645389bbeb3d6db4fd1ed90ef/ModInstantPower.cs)). Placeable powers are towers with `towerModel.isPowerTower == true` and `towerModel.powerName` (InventoryPatches.cs).

Low-level path that does **not** consume an owned power:

```csharp
// PowersInShop/ModInstantPower.cs (doombubbles, MIT)
Sim.powerManager.Activate(at, ref powerModel, InGame.Bridge.GetInputId());
```

`Simulation.powerManager.Activate(Vector2 at, ref PowerModel, int inputId)` fires the effect directly. PowersInShop pairs it with its own cash charge. **Do not use it for a "use my power" tool**: it would hand out free powers, which breaks the no-progression-manipulation rule.

**Restrictions per mode.**

- `InGameData.CurrentGame.ArePowersAllowed()` ([InstaMonkeyReworkMod.cs](https://github.com/doombubbles/InstaMonkeyRework/blob/1563930f9e911f256be3a0fe626e8c4b417c644c/InstaMonkeyReworkMod.cs)) is false in CHIMPS and in modes that ban powers. **UNCONFIRMED**: that it covers every case.
- Also honor `PowerModel.isDisabledByGameMode`, `availableInMode` and `canBeActivatedBetweenRounds`, and `PowerInventory.powerMaxes` for challenge limits.
- Many mods skip `InGame.instance.GameType == GameType.Rogue` (Legends), and `IsSpectatorMode` in co-op (MultiPlace.cs, InGameHeroSwitch.cs).

### 3.4 Buying powers with Monkey Money

The model data is `PowerModel.cost` and `CanBePurchasedWithMM`. No mod I read drives the store's buy flow, so the store UI class and purchase method are **UNCONFIRMED**. Find them at runtime, for example a Powers store screen with a `PowerSelectButton` (that class exists: [ClearAlerts.cs](https://github.com/doombubbles/UsefulUtilities/blob/505430fdc286c4617d8295a15b4a47a42b36b90b/Utilities/ClearAlerts.cs) uses `PowerSelectButton.powerModel` and `UpdatePowerDisplay()`). The safe approach is to click the real UI buttons, so the game does its own server-side validation. Never write `powersData` or `monkeyMoney` directly. Mod Helper's `GameExt.AddMonkeyMoney` and `SetMonkeyMoney` exist ([GameExt.cs#L279-L300](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Extensions/GameExt.cs)), and are exactly what we must not expose.

---

## 4. Insta-monkeys

### 4.1 Owned instas (read-only)

- `ProfileModel.instaTowers` is `Dictionary<string baseTowerId, List<InstaTowerModel>>` ([ProfileManagement.cs#L88-L89](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Api/Internal/ProfileManagement.cs)).
- **Which `InstaTowerModel`.** The dictionary is declared in a file that imports `Il2CppAssets.Scripts.Models.Profile`, so the profile one is most likely `Il2CppAssets.Scripts.Models.Profile.InstaTowerModel`. A different class, `Il2CppAssets.Scripts.Models.Powers.InstaTowerModel(name, baseTowerModel, towerModel)`, also exists ([CreateModelExt.cs#L21715](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Extensions/ModelExtensions/CreateModelExt.cs)). **UNCONFIRMED** which one the profile holds.
- **Confirmed members.** List entries have `isNew` (ClearAlerts.cs). The in-match button exposes `instaTowerModel.name` and `instaTowerModel.tier` ([InstaMonkeyReworkMod.cs](https://github.com/doombubbles/InstaMonkeyRework/blob/1563930f9e911f256be3a0fe626e8c4b417c644c/InstaMonkeyReworkMod.cs)). The per-entry tiers array and count fields are **UNCONFIRMED**.
- **Ids and tiers.** An insta is just a regular TowerModel of a tier combination, for example `"DartMonkey-520"`. The consume call takes `(baseId, int[] tiers)`: `Btd6Player.ConsumeInstaTower(def.baseId, def.tiers)`, where `Btd6Player` is `Game.instance.GetBtd6Player()` (see `GameExt.GetBtd6Player`). Every shop tower has insta artwork, `VanillaSprites.<Tower>Insta000` ([VanillaSprites.cs](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Api/Enums/VanillaSprites.cs)), including Desperado, Mermonkey, BeastHandler, SkyWarden and Bloonscrapper. Heroes have no instas.

### 4.2 Placing an insta in a match

Vanilla flow, confirmed from InstaMonkeyRework and MultiPlace:

1. **Open the insta menu.** `rightMenu.ShowPowersMenu()`, then `powersMenu.ShowInstaMonkeys()`, then `powersMenu.instaTowersMenu.Show(baseTowerModel)`. The buttons are `StandardInstaTowerButton` (`instaTowerModel`, `GetUseCount()`, `powerCountText`, `SetPower(PowerModel, bool isInsta)`, `UpdateUseCount(int)`). Note that an insta button is backed by a `PowerModel` whose `.tower` is the insta TowerModel.
2. **Enter insta mode.** `InputManager.PrimeInsta(instaButton, instaModel)`. State: `inInstaMode`, `instaButton`, `instaModel` (a TowerModel); `ExitInstaMode()` leaves.
3. **Commit.** Commit the same way as §3.3 (`TryPlace` at `CursorPositionWorld`). On placement the game calls `Btd6Player.ConsumeInstaTower(baseId, tiers)` from the `Tower.OnPlace` path. InstaMonkeyRework blocks that call to make instas reusable, which shows it is the consumption point. The placed tower has `worth == 0`.

Bridge alternative: `UnityToSimulation.CreateTowerAt(inputId, Vector2 at, TowerModel, ObjectId, bool <5th>, Action<bool> callback, ignoreInventoryChecks:, ignorePlacementChecks:, costOverride:)`, from [Mod Helper ModTest.cs#L511-L537](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Api/Testing/ModTest.cs):

```csharp
// BTD-Mod-Helper Api/Testing/ModTest.cs
bridge.CreateTowerAt(inputId, at, towerModel, ObjectId.Invalid, false,
    new Action<bool>(success => { }),
    ignoreInventoryChecks: ignoreInventoryChecks, ignorePlacementChecks: ignorePlacementChecks,
    costOverride: costOverride);
```

The unnamed 5th `bool` is **UNCONFIRMED** (plausibly `isInstaTower`). Even if it is, creating an insta through the bridge would not call `ConsumeInstaTower` from the profile, so it would create a free insta. The UI path is the correct one.

**Restrictions.** Instas follow `ArePowersAllowed()`: InstaMonkeyRework only opens the insta menu when `InGameData.CurrentGame.ArePowersAllowed()` is true. The per-match tower inventory (`towerMaxes`) and the tier cap still apply. **UNCONFIRMED**: whether instas count against challenge tower limits.

---

## 5. Hero-specific panels

### 5.1 Geraldo's shop

- **Item data.** `Il2CppAssets.Scripts.Models.GeraldoItems.GeraldoItemModel`, listed in `gameModel.geraldoItemModels` and looked up with `GameModel.GetGeraldoItemWithName(name)` ([AbilityChoice GeraldoAbilityChioce.cs](https://github.com/doombubbles/AbilityChoice/blob/62d6d4481e955ec3964abb1bec77508a9406b424/GeraldoAbilityChioce.cs), [BuffsInShop ModBuffInShopGeraldo.cs](https://github.com/doombubbles/BuffsInShop/blob/9fc63b6/ModBuffInShopGeraldo.cs)). Constructor fields ([CreateModelExt.cs#L19419](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Extensions/ModelExtensions/CreateModelExt.cs)): `name`, `locsId`, `behaviorModels`, `cost`, `canBeActivatedBetweenRounds`, `defaultIcon`, `towerId`, `onlyReplenishIfNonePlaced`, `showBuffsForTower`, `startingQuantity`, `maxQuantity`, `roundsToReplenish`, `amountToReplenish`, `levelUnlockedAt`, `bannedForModes`, `maxPurchases`, `showGeraldoRangeCircle`, `blockPurchaseIfTowerPlaced`, `defaultIconSwaps`, `iconSwapLevels`.
- **Model hierarchy.** `GeraldoItemModel` and the Corvus spell models appear to share the base class `Il2CppAssets.Scripts.Models.TowerBasedShopItemModel(name, locsId, defaultIcon, defaultIconSwaps, iconSwapLevels)` ([CreateModelExt.cs#L39856](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Extensions/ModelExtensions/CreateModelExt.cs)). The evidence is that `CorvusSpellbookUi.TowerBasedShopItemModel.Is(out CorvusInstantSpellModel)` works ([CorvusHandler.cs](https://github.com/doombubbles/AbilityChoice/blob/62d6d4481e955ec3964abb1bec77508a9406b424/CorvusHandler.cs)). For Geraldo, **UNCONFIRMED**.
- **v58.1 items** ([GeraldoItems/](https://github.com/Btd6ModHelper/btd6-game-data/tree/ecbe17b39e/GeraldoItems)), as id (unlock level, cost, starting/max quantity):
  - **Level 0:** `ShootyTurret` (250, 2/4), `StackOfOldNails` (50, 4/10), `CreepyIdol` (120, 1/4), `JarOfPickles` (150, 2/4)
  - **Levels 2-9:** `RareQuincyActionFigure` (2, 650, 1/1; banned in Clicks/Deflation/BossRush), `SeeInvisibilityPotion` (3, 200), `TubeOfAmazoGlue` (4, 150), `SharpeningStone` (5, 200), `WornHerosCape` (6, 1750), `BladeTrap` (7, 650), `BottleHotSauce` (8, 650), `Fertilizer` (9, 300; banned in Clicks)
  - **Levels 10-20:** `PetRabbit` (10, 1750), `RejuvPotion` (11, 2000), `GenieBottle` (12, 2500), `ParagonPowerTotem` (20, 26000)
- **Item kinds.** Items with a `towerId` (`ShootyTurretTower`, `CreepyIdolTower`, `GenieBottleTower`, `RareQuincyActionFigureTower`, `ParagonPowerTotemTower`) place a tower, and that tower has `towerModel.isGeraldoItem` ([SacrificeHelper.cs](https://github.com/doombubbles/UsefulUtilities/blob/505430fdc286c4617d8295a15b4a47a42b36b90b/Utilities/SacrificeHelper.cs)). The others are applied at a point or onto a tower through behavior models: `BottleHotSauceBehaviorModel`, `FertilizerBehaviorModel`, `SharpeningStoneBehaviorModel`, `JarOfPicklesBehaviorModel`, `SeeInvisibilityPotionBehaviorModel`, `GeraldoCreateProjectileModel`, `GeraldoChangeTowerBehaviorModel`, `PetRabbitBehaviorModel` and `RejuvPotionBehaviorModel`. Each has `IsTowerModelValid(towerModel)` for tower-targeted items ([BuffsInShop Buff/*.cs](https://github.com/doombubbles/BuffsInShop/tree/9fc63b6/Buff)). `RestockGeraldoInventoryOnUpgradeModel` on the Geraldo tower refills stock on level-up.
- **Buy and use.** Buying an item means primes placement and placing commits the purchase:
  - Prime with `InputManager.PrimeTowerShopItem(towerBasedShopItemUi, towerShopItemModel)`; state is `inGeraldoShopItemMode`, `towerBasedShopItemUi` and `towerShopItemModel`; `ExitGeraldoItemMode()` leaves ([MultiPlace.cs](https://github.com/doombubbles/UsefulUtilities/blob/505430fdc286c4617d8295a15b4a47a42b36b90b/Utilities/MultiPlace.cs)).
  - Then commit at a world position with the §3.3 cursor technique.
  - The shop panel is reached by selecting Geraldo (opening his TowerSelectionMenu). It is a "secondary selection menu" (`TowerSelectionMenu.instance.IsSecondarySelectionMenuVisible()`, [CorvusHandler.cs](https://github.com/doombubbles/AbilityChoice/blob/62d6d4481e955ec3964abb1bec77508a9406b424/CorvusHandler.cs)).
  - **UNCONFIRMED**: the item-button UI class (likely a `TowerBasedShopItemUi` subclass), the sim-side stock manager (the current per-item quantity is not in the model), and whether a purchase without placement is possible.

### 5.2 Corvus's spellbook

All of the following is confirmed in [AbilityChoice CorvusHandler.cs](https://github.com/doombubbles/AbilityChoice/blob/62d6d4481e955ec3964abb1bec77508a9406b424/CorvusHandler.cs), [AbilityChoiceMod.cs#L347-L357](https://github.com/doombubbles/AbilityChoice/blob/62d6d4481e955ec3964abb1bec77508a9406b424/AbilityChoiceMod.cs) and [Corvus/Nourishment.cs](https://github.com/doombubbles/AbilityChoice/blob/62d6d4481e955ec3964abb1bec77508a9406b424/AbilityChoices/Hero/Corvus/Nourishment.cs).

- **Manager.** `Simulation.GetCorvusManagerExists(int owner)` and `Simulation.GetCorvusManager(int owner)` return a `CorvusManager` (namespace `Il2CppAssets.Scripts.Simulation.Corvus.TowerManager`).
- **Reading state.**
  - `AvailableMana` holds the current mana. The max mana field is **UNCONFIRMED**.
  - `IsSpellActive(CorvusSpellType)`, `CanSpellBeCast(CorvusSpellType)`, `HasEnoughManaForSpell(CorvusSpell)` and `LookupSpellByType(CorvusSpellType)` return the spell's state.
  - `activeContinuousSpells` and `activeInstantSpells` are dictionaries; their timings have `FramesRemainingActive` and `totalFramesActive`.
  - `spellRestrictions` holds per-spell restrictions, and `IsManaDraining()` tells whether mana is going down.
  - `GetSpellStatus(type)` returns a `CorvusSpellStatus(spellType, isActive, canSpellBeCast, <cooldown>, <duration>)`.
- **Bridge (UI-thread) query.** `InGame.Bridge.GetCorvusSpellStatus(CorvusSpellType, inputId)`.
- **Casting.** `CorvusManager.CastSpell(CorvusSpellType)`. Instant spells stop with `CancelInstantSpell(type)`. Don't call `TryConsumeMana(...)` directly. Calling `CastSpell` directly skips the network/bridge action layer. In single player this is probably fine, but for co-op safety prefer clicking the spellbook UI (`CorvusSpellbookUi`, `CorvusSpellbookSpellUi` with `corvusSpellModel` and `manaCost`, `UpdateDeactivateButton()`, `DeactivateSelectedSpell()`). **UNCONFIRMED**: whether a bridge-level `CastCorvusSpell` exists.
- **Spell models** (`Il2CppAssets.Scripts.Models.CorvusSpells.*`) sit on the Corvus TowerModel as `CorvusSpellModel` behaviors. There are two subtypes, `CorvusInstantSpellModel` and `CorvusContinuousSpellModel`, with fields `spellType`, `locsId`, `unlocksAtLevel`, `initialManaCost`, `ongoingManaCost` (continuous), `cooldown`, `duration` and `defaultIcon` ([CorvusAbilityChoice.cs](https://github.com/doombubbles/AbilityChoice/blob/62d6d4481e955ec3964abb1bec77508a9406b424/CorvusAbilityChoice.cs)).
- **`CorvusSpellType` ordinals in v58.1.** Read from `Towers/Corvus/Corvus 20.json`: Aggression=0, Malevolence=1, Spear=2, Storm=3, AncestralMight=4, Recovery=5, SoulBarrier=6, Frostbound=7, Ember=8, Overload=9, Repel=10, Haste=11, Echo=12, Trample=13, Nourishment=14, Vision=15. Match by name with `Enum.Parse<CorvusSpellType>`, not by ordinal.
- **Unlock level and mana cost in v58.1:**
  - **Continuous spells** (cost is initial + ongoing): Spear (lv1, 100+10), Aggression (lv5, 50+5), Malevolence (lv7, 60+6), Storm (lv8, 120+12).
  - **Instant spells:** Repel (lv1, 150), Nourishment (lv1, 0), Haste (lv3, 50), Echo (lv3, 300), SoulBarrier (lv4, 40), Trample (lv4, 180), Frostbound (lv5, 220), Vision (lv5, 170), Ember (lv6, 150), AncestralMight (lv7, 550), Recovery (lv10, 140), Overload (lv13, 620).
- **Other parts of Corvus.** Spirit Walk, Soul Harvest and Dark Ritual are ordinary `AbilityModel` abilities, handled by the generic ability tool. Passive bonuses are `AttunementModel`, `BalanceModel` and `SpiritualWillModel`. The Spirit sub-tower uses `SpiritTowerMovementModel`.

### 5.3 Rosalia

- **What she has.** In v58.1 Rosalia has `AirUnitModel` + `RosaliaMovementModel` (automatic pursuit or jump movement; `isGlobal` from level 7 "Flight Boost"), `SwapProjectileModel` (automatic laser/grenade swap; `emitBoth` from level 18), `FlightBoostAbilityModel` (an ability) and a workshop (`DiscountZoneModel` + `BuffTowerSellValueInRadiusModel` "Tinker Targets"). Sources: export plus [AbilityChoice Rosalia/FlightBoost.cs](https://github.com/doombubbles/AbilityChoice/blob/62d6d4481e955ec3964abb1bec77508a9406b424/AbilityChoices/Hero/Rosalia/FlightBoost.cs) and [TacticalTweaks EngineerTinkerTarget.cs](https://github.com/doombubbles/TacticalTweaks/blob/66bd9f3/Tweaks/EngineerTinkerTarget.cs). Her targeting uses AirUnit variants: First, Last, Close and Strong (`Target*AirUnitModel`).
- **No toggle in the model.** Nothing in her v58.1 model is a user toggle, so the "swap" looks automatic. AbilityChoice's text mentions a "Jetpack mode".
- **UNCONFIRMED:** whether her selection menu has a mode button (Jetpack/Workshop) and what it calls. If it exists, it is most likely a TSM theme custom button. The generic route for those is `TowerToSimulation.PerformCustomUIAction(inputId, buttonId)`, as PowersInShop uses for `TSMThemeEnergisingTotem` and `TSMThemeSuperMonkeyBeacon` ([TsmPatches.cs](https://github.com/doombubbles/PowersInShop/blob/7a89bbbdb229de8645389bbeb3d6db4fd1ed90ef/Patches/TsmPatches.cs)). Check at runtime.

### 5.4 Other heroes with special controls (from the v58.1 models)

| Hero | Special control | How to drive it |
|---|---|---|
| Etienne | Drone "modes" are **target priorities**: `TargetFirstModel`, `TargetDivideAndConquerModel`, `TargetZoneDefenceModel` (`isSelectable: true`); also `UCAVModel` and `DroneSwarmModel` abilities | Generic set-targeting tool (doc 02) |
| Quincy (v58) | `ToggleFocusStanceModel` (`mutatorId "FocusStance"`, `swapWeapon`) and `ZephyrSenseToggleModel` | TSM toggle button. Class/method **UNCONFIRMED**; probably `PerformCustomUIAction` |
| Gwendolin, Obyn, Ezili | `TargetSelectedPointModel` on sub-attacks (point targeting) | Generic "set target point" (doc 02) |
| Striker Jones | `TargetPointerModel` | Point targeting |
| Silas | Shared-range targeting (`Target*SharedRangeModel`), `TrackManuallyGivenTargetModel` | Targeting tool; manual target **UNCONFIRMED** |
| Psi | `TargetEliteTargettingModel` (not selectable) | None |
| Sauda, Adora, Pat, Benjamin, Churchill, Brickell | Abilities only | Generic ability tool |
| DanDMonke | `MorphTowerModel` and `RedeployModel` (teleport a monkey; helper text key `DanDMonkeTeleportMonkey`) | Ability that then needs a target: a custom input mode. `InputManager.PrimeCustomInput(...)` and `ExitCustomMode()` exist ([ModCustomInput.cs](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4ef/BloonsTD6%20Mod%20Helper/Api/Towers/ModCustomInput.cs)); the commit position is again `CursorPositionWorld`. **UNCONFIRMED** |
| Geraldo, Corvus | See §5.1 and §5.2 | — |

`ModCustomInput` shows the custom-input lifecycle. It creates a `SelectPointInput` with callbacks `OnValidPositionCursorUp(customInput, cursorPosWorld, isCursorInWorld)` and `IsPositionValid(...)`. This is the same machinery that vanilla "select a point" abilities most likely use.

---

## 6. Recommended C# shape for the mod

```csharp
// Read-only account data (menu or in-game)
var profile = Game.instance.GetPlayerProfile();       // ProfileModel
string primaryHero = profile.primaryHero;
var heroes = profile.unlockedHeroes;                    // set of ids
var instas = profile.instaTowers;                       // baseId -> List<InstaTowerModel>
var powers = profile.powersData;                        // name -> power data (count field UNCONFIRMED)

// In-match
var bridge = InGame.Bridge;                             // UnityToSimulation
int me = bridge.GetInputId();
string heroId = bridge.players[me].hero;
var im = InGame.instance.InputManager;                  // Mod Helper extension property
bool powersOk = InGameData.CurrentGame.ArePowersAllowed();

// Corvus
if (bridge.Simulation.GetCorvusManagerExists(me)) {
    var corvus = bridge.Simulation.GetCorvusManager(me);
    float mana = corvus.AvailableMana;
    var status = bridge.GetCorvusSpellStatus(CorvusSpellType.Haste, me);
    if (status.canSpellBeCast) corvus.CastSpell(CorvusSpellType.Haste);
}
```

All UI-mode calls (`PrimePower`, `PrimeInsta`, `PrimeTowerShopItem`, `TryPlace`) must run on Unity's main thread. Hand them from the HTTP thread to the main thread through a `ConcurrentQueue` drained in `OnUpdate`.

> **Correction (synthesis pass, 2026-12-19).** This paragraph first said to queue the calls from the HTTP thread with Mod Helper's `TaskScheduler.ScheduleTask(...)`. That is unsafe. `TaskScheduler` calls `MelonCoroutines.Start`, which appends to a plain `List` or calls into Unity, and neither is thread-safe (doc 01 §4.2, `MelonLoader/Utils/MelonCoroutines.cs@v0.7.4`). MultiPlace.cs and InstaMonkeyRework call `TaskScheduler` from main-thread code only. Use `TaskScheduler` only after a job is already running on the main thread, for steps that span several frames.

---

## Open questions

1. **Owned power count.** The field name on `ProfileModel.powersData[name]` (likely `quantity`) and the profile `InstaTowerModel` fields (`tiers`, `tier`, `quantity`?), plus which namespace the profile `InstaTowerModel` lives in (`Models.Profile` or `Models.Powers`). Verify with UnityExplorer-BTD6 (doombubbles fork) at runtime. Don't install it on the user's machine without asking.
2. **Committing at a coordinate.** Is overriding `InputManager.CursorPositionWorld` / `cursorPositionWorld` and calling `TryPlace()` the cleanest way to commit a power, insta or Geraldo item at an exact world coordinate, and does it consume exactly one owned power or insta? Alternatively, is there a `UnityToSimulation` method for powers (for example `ActivatePowerAt` or `CreatePowerAt`) that also consumes from the profile? Neither was observed in mod source.
3. **`CreateTowerAt`'s 5th `bool`.** What it means (possibly `isInstaTower`), and whether `costOverride` or `ignoreInventoryChecks` stay safe in normal play.
4. **Geraldo's runtime stock.** Where current stock and restock timers live (no manager seen), which UI class holds the item buttons, and how items that need a target tower are aimed.
5. **Hero-level purchase.** Does `UnityToSimulation.UpgradeHeroToLevel(...)` charge in-game cash by itself? Which class and field hold current hero XP (`Simulation.Towers.Behaviors.Hero.xp`?)?
6. **TSM toggles.** Which TSM theme and button ids exist for Quincy's Focus Stance and Zephyr Sense toggles, any Rosalia mode button, and DanDMonke's Redeploy target input. Can `TowerToSimulation.PerformCustomUIAction(inputId, buttonId)` drive all of them?
7. **Monkey Money store.** The class and method for buying powers with MM, so we can click through the real UI instead of writing profile data.
8. **Version drift.** The game-data export is v58.1 (2026-12-04); the local build is likely v58.2. Recheck hero/tower lists and `CorvusSpellType` ordinals at startup by enumerating `Game.instance.model.heroSet`, `towerSet`, `powers` and `geraldoItemModels`, rather than hardcoding them.
9. **Bloonscrapper constant.** Does a `TowerType.Bloonscrapper` constant exist, or only the string id `"Bloonscrapper"`?
10. **Co-op.** Do direct `CorvusManager.CastSpell` calls sync, or must they go through bridge actions? Our scope is single player, but we should guard on `InGame.instance.IsCoop` and `bridge.IsSpectatorMode`.
