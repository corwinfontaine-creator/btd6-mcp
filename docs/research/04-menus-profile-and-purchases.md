# 04 – Menus, game-mode detection, profile data and normal purchase flows (BTD6 IL2CPP)

Researched 2026-12-19 for `btd6-mcp` (target: Steam BTD6 build 27219645, likely v58.2, Unity 6000.3.28f1, IL2CPP, MelonLoader + BTD6 Mod Helper).

**Method.** Everything here comes from open-source mods' source (read through `gh api`), from BTD6 Mod Helper's own source, and from Ninja Kiwi's public Open Data API. I did not decompile the game. Class and member names are the Il2CppInterop-generated names as open-source mods use them (namespace prefix `Il2Cpp…`). **Ninja Kiwi renames members between updates.** Each claim names its source, and I favored code pushed in 2026, which is the BTD6 v50+ era.

Pinned source commits (read on 2026-12-19):

| Repo | Commit | Last push | Why it matters |
|---|---|---|---|
| gurrenm3/BTD-Mod-Helper | `1ba9e4ef` | 2026-12-16 | The framework itself: `Instances`, `GameExt`, `InGameExt`, `ModTest`, patches |
| pedersebastian/CustomBossChallenge | `04bc075a` | 2026-12-18 | The most thorough in-game test suite: start/restart/continue/defeat/popups, notes on the v58.0 behaviour change |
| Antonzlo/btd6-knowledge-dumper | `2d1fb0e9` | 2026-12-02 | Scripted menu navigation (MK tree, mode screen, hero screen, starting a sandbox match, quitting) |
| mesrefoglu/NextLevelButton | – | 2026-05-17 | Victory screen → home → start the next mode |
| doombubbles/TimeMachine | – | 2026-12-10 | Loading checkpoints, `GameType`, `chalType`, every defeat-screen type |
| doombubbles/RetryAnywhere | – | 2026-12-04 | `DefeatScreen`, checkpoint costs |
| MaliciousFiles/EditPlayerData | `9068e2fd` | 2026-12-16 | The fullest catalogue of `ProfileModel` field names. We read it only for field names. It **writes** the profile, which we must never do. |
| doombubbles/UsefulUtilities, MegaKnowledge, PowersInShop, InstaMonkeyRework, boss-rounds | – | 2023–2026 | Assorted UI and profile member names |

---

## 1. Singletons and entry points

From Mod Helper `Api/Helpers/Instances.cs` and `Extensions/GameExt.cs` ([Instances.cs@1ba9e4ef](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4efa0f9563760db9d2cedbff857c5dea664/BloonsTD6%20Mod%20Helper/Api/Helpers/Instances.cs)):

| What | Expression | Notes |
|---|---|---|
| Game root | `Il2CppAssets.Scripts.Unity.Game.instance` | |
| Player | `Game.instance.playerService.Player` (type `Btd6Player`). Shorthand `Game.Player`, or Mod Helper's `Game.instance.GetBtd6Player()` | |
| Profile | `Game.Player.Data` (type `Il2CppAssets.Scripts.Models.Profile.ProfileModel`). Mod Helper: `Game.instance.GetPlayerProfile()` | |
| Base game model | `Game.instance.model` (`GameModel`): `towerSet`, `heroSet`, `powerSet`, `powers`, `allKnowledge` | |
| Static game data | `Il2CppAssets.Scripts.Data.GameData.Instance`: `mapSet`, `mods` (game modes), `rankInfo`, `trophyStoreItems` | |
| Next match settings | `InGameData.Editable` (mutable). Reset it with `InGameData.CreateNewInstance()` | `Il2CppAssets.Scripts.Unity.UI_New.InGame` |
| Current match settings | `InGameData.CurrentGame` (`ReadonlyInGameData`) | |
| In match | `InGame.instance`, which is null outside a match. Bridge is `InGame.instance.bridge` (`UnityToSimulation`) | |
| Menus | `Il2CppAssets.Scripts.Unity.Menu.MenuManager.instance` | |
| Popups | `Il2CppAssets.Scripts.Unity.UI_New.Popups.PopupScreen.instance` | |
| Loader | `Il2CppAssets.Scripts.Unity.UI_New.UI.instance` (`LoadGame`, `LoadGameEnumerator`, `mapLoader`) | |
| Game version | `Game.Version` ([TimeMachine](https://github.com/doombubbles/TimeMachine/blob/main/TimeMachineMod.cs) compares `saveModel.gameVersion != Game.Version.ToString()`). Also `UnityEngine.Application.version` (used by chrismaghuhn/bloons-ML `PlayerProbe.cs`) | |

**Threading.** Every call below touches Unity or IL2CPP objects and must run on the Unity main thread. The HTTP server should queue the work and run it from `OnUpdate`, or with `MelonCoroutines.Start(...)` for anything that has to wait across frames. Every source mod drives these flows as coroutines that poll for state.

---

## 2. Menu navigation

### 2.1 Menu names and state

Menu names confirmed from source:

| Name | Screen | Source |
|---|---|---|
| `"MainMenuUi"` | main menu (also the scene name) | Mod Helper [`ModTest.cs`](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4efa0f9563760db9d2cedbff857c5dea664/BloonsTD6%20Mod%20Helper/Api/Testing/ModTest.cs) (`MainMenuScene = "MainMenuUi"`); knowledge-dumper |
| `"KnowledgeMainUI"` | Monkey Knowledge | knowledge-dumper `Mod.cs` (`Menus.OpenMenu("KnowledgeMainUI", null, false)`) |
| `"ModeSelectUI"` | mode / difficulty screen | knowledge-dumper |
| `"HeroDetailsUI"` | hero select | knowledge-dumper |
| `"CoopLobbyUI"` | co-op lobby | Antonzlo/btd6-relay-log `ReturnToLobby.cs` |
| `"MapSelectUI"` | map select (scene name) | Mod Helper `Api/UI/MapSelectUI.cs` (`SceneManager.GetSceneByName("MapSelectUI")`) |

Names for the upgrade screen, the powers/insta shop and the store are **UNCONFIRMED**. Find them at runtime by logging `MenuManager.instance.GetCurrentMenuName()` while a person opens each screen. knowledge-dumper does exactly that in `OnUpdate`/`WhereAmI()`.

`MenuManager` members in use:

- `OpenMenu(string name, Il2CppSystem.Object data, bool)`
- `CloseAllMenus()`, `Back()`, `GoToMainMenu()`
- `IsTransitioning`, `IsClosingOrOpeningMenu`, `IsAnyMenuOpen()`
- Static `MenuManager.IsIngame`
- `GetCurrentMenu()` (use `.Is<MainMenu>()`), `GetCurrentMenuName()`, `GetPreviousMenuName()`, `GetMenuStack()` (tuples `(name, data)`), `CurrentScene`, `IsCurrentMenu(name)`
- `currMenu.Item2`

Sources: knowledge-dumper, CustomBossChallenge `Tests/CustomBossTest.cs`, NextLevelButton, Mod Helper `GameExt.GetCoopLobbyScreen`.

The "main menu ready" predicate Mod Helper itself uses (`ModTest.IsMainMenuReady`):

```csharp
InGame.instance == null && MenuManager.instance != null &&
!MenuManager.instance.IsTransitioning &&
MenuManager.instance.IsCurrentMenu("MainMenuUi") &&
MenuManager.instance.GetCurrentMenu().Is<MainMenu>();
```

Title screen: Mod Helper sets `TitleScreen.playButtonClicked = true` to get past it (`ModTest.EnsureOnMainMenuWithNoPopUps`).

### 2.2 Popups

From CustomBossChallenge `Tests/CustomBossTest.cs`, NextLevelButton and Mod Helper `ModTest`:

- `PopupScreen.instance.GetFirstActivePopup()` returns a `Popup` or null.
- `popup.OKClicked()` and `popup.CancelClicked()` confirm or cancel the way a click would.
- `PopupScreen.instance.HideAllPopups()` and `PopupScreen.instance.IsPopupActiveOrLoading()`.
- `PopupScreen.instance.SafelyQueue(screen => screen.ShowOkPopup(...))` and `ShowPopup(Placement, title, body, okAction, okText, cancelAction, cancelText, TransitionAnim[, BackGround])` (TimeMachine).

Recommendation: expose popups as an MCP tool: read the popup's title/body text plus OK/Cancel. Every purchase confirmation becomes visible to Claude, and with the user's confirm setting, to the user. Never auto-dismiss a popup we did not expect.

### 2.3 Gotchas the source authors found

- **Start matches only from a settled main menu.** knowledge-dumper: "a match must start from the main menu: loading it over another menu leaves an empty blurred screen". It calls `MenuManager.CloseAllMenus()`, waits for `!IsTransitioning`, waits 1 s, then calls `LoadGame`.
- **BTD6 58.0 regression.** CustomBossChallenge `CustomBossTest.GetToMainMenu`: "Since BTD6 58.0, Mod Helper's helper calling GoToMainMenu while the victory or defeat screen is still the current menu stops the main menu from loading (#342)." Their workaround: in a match, use `InGame.instance.ReturnToMainMenu().StartCoroutine()`. Outside a match, call `MenuManager.instance.Back()` up to 5 times.
- "Menus ignore requests to open while another menu is still opening or closing." Poll `IsClosingOrOpeningMenu` / `IsTransitioning` before every `OpenMenu`.

---

## 3. Starting a game

### 3.1 The pattern every current mod uses

```csharp
// from mesrefoglu/NextLevelButton NextLevelButton.cs (2026), condensed
PopupScreen.instance?.HideAllPopups();
MenuManager.instance.CloseAllMenus();           // then wait until !IsAnyMenuOpen() && !IsClosingOrOpeningMenu
InGameData.CreateNewInstance();
var gameData = InGameData.Editable;
gameData.SetupNormalGame(map, null);            // second arg UNCONFIRMED (passed null)
gameData.selectedMap = map;                     // e.g. "Tutorial" (= Monkey Meadow)
gameData.selectedDifficulty = difficulty;       // "Easy" | "Medium" | "Hard"
gameData.selectedMode = mode;                   // e.g. "Standard", "Clicks"
UI.instance.LoadGame(null, null, null, true, false);
```

Other call shapes seen:

- `UI.instance.LoadGame(null, null, null, false, false)`: knowledge-dumper (sandbox), CustomBossChallenge `Creator/BossGameLauncher.cs`.
- `UI.instance.LoadGame(null, null, save, false, false)`: loads from a `MapSaveDataModel` (CustomBossChallenge `Continue`, xLucyu/CEditorBoss).
- `UI.instance.LoadGame(mapSaveData: mapSaveData)` shows that the **3rd parameter is `mapSaveData`** (mend-dev/BTD6Rogue, 2024).
- Coroutine variant: `UI.instance.LoadGameEnumerator(null, null, null, false, false, false)` (CustomBossChallenge test base; 6 parameters). Mod Helper `ModTest.LoadIntoGame` calls it with no arguments.

The meaning of the 4th and 5th bools is **UNCONFIRMED**. NextLevelButton passes `true` as the 4th, the others `false`. Mod Helper patches `UI.LoadGame` with a Prefix in `Patches/UI/UI_LoadGame.cs`. That prefix runs for any `ModGameMode`, which is harmless for vanilla modes.

knowledge-dumper also warns: "sandbox: a new standard game here could replace a saved game on this map". Starting a non-sandbox game on a map that has a save presumably overwrites it. See 4.1. The MCP tool should check `Game.Player.Data.GetSavedMap(mapId, out save)` first, and tell the user or ask them before starting a new game over an existing save.

Boss events, challenges and odysseys use their own setup methods, found in source:

- `InGameData.Editable.SetupBossChallenge("", bossType, elite, isRanked, dcm, LeaderboardScoringType.GameTime)` (CustomBossChallenge, CEditorBoss).
- `SetupBoss(eventId, bossType, isElite, bool, BossGameData.DefaultSpawnRounds, dcm, scoringType)` (boss-rounds, 2023, older).

For the MCP, launch events **through their own menu screens** (the event buttons) rather than recreating these calls. Building ranked or event data by hand is the kind of manipulation the project's scope excludes.

### 3.2 Going through the real menus (a higher-fidelity alternative)

knowledge-dumper sets `InGameData.Editable.selectedMap` and `.selectedDifficulty`, then calls `MenuManager.OpenMenu("ModeSelectUI", null, false)`. That screen is `Il2CppAssets.Scripts.Unity.UI_New.Main.ModeSelect.ModeScreen`, with groups `easyModes`, `mediumModes` and `hardModes` that contain `ModeButton`s with a `modeType` string. The game's own handler when a mode is picked is `ModeScreen.OnModeSelected(string modeType)`, which doombubbles/boss-rounds patches (2023, so the name may have changed since). Calling `OnModeSelected(mode)` on the open `ModeScreen` should follow the game's own validation: unlocked mode, map unlocked, and the continue-save prompt. **UNCONFIRMED** whether it shows the "overwrite save?" popup.

Map select screen: `MapSelectScreen` (`Open`, `LoadMap`, `mapSelectTransition.UpdateMaps()`) and `MapButton` (`Init`, `mapId`, `savedData`, `continueIcon`) (UsefulUtilities `SinglePlayerCoop.cs`, 2026).

### 3.3 Ids

**Mode ids** come from `GameData.Instance.mods[i].name`. Mod Helper generates its `GameModeType` constants from that list (`Api/Internal/Generators/GameModeTypeGeneartor.cs`). Current [`Api/Enums/GameModeType.cs`](https://github.com/gurrenm3/BTD-Mod-Helper/blob/master/BloonsTD6%20Mod%20Helper/Api/Enums/GameModeType.cs) (last regenerated 2026-05-29, commit `e835bf62`):

`AlternateBloonsRounds, Apopalypse, Clicks (= CHIMPS), CoopDeflationCash2/3/4, CoopStandardCash2/3/4, Deflation, DoubleMoabHealth, Easy, HalfCash, Hard, Impoppable, MagicOnly, Medium, MilitaryOnly, PrimaryOnly, Reverse, Sandbox, Tutorial`

`"Standard"` is also used as a mode id (NextLevelButton; the dumper notes "Standard and Sandbox sit under every difficulty"). The plain difficulty names `Easy`/`Medium`/`Hard` also appear as mode names. Several code paths compare `mode == difficulty`, so normalise both "Standard" and "<difficulty>" to Standard when reading.

Mode → difficulty (NextLevelButton's progression table, consistent with the dumper's `ModeDifficulty()` output):

- Easy: Standard, PrimaryOnly, Deflation
- Medium: Standard, MilitaryOnly, Apopalypse, Reverse
- Hard: Standard, MagicOnly, DoubleMoabHealth, HalfCash, AlternateBloonsRounds, Impoppable, Clicks
- Sandbox works with every difficulty.

Build this table at runtime from `ModeScreen` (dumper method) rather than hard-coding it.

**Map ids** come from `GameData.Instance.mapSet.Maps.items`, with fields `id`, `isDebug`, `isBrowserOnly`. The dumper skips the debug and browser-only ones. Monkey Meadow's id is `"Tutorial"` (dumper, Mod Helper `ModTest.DefaultMap`). The map difficulty-category field name is **UNCONFIRMED**. Map unlock state: `Game.Player.Data.mapInfo.IsMapUnlocked(id)`, `mapInfo.GetMap(id)` (EditPlayerData; the same repo's `mapInfo.UnlockMap` is a profile edit, forbidden).

**Difficulty strings:** `"Easy"`, `"Medium"`, `"Hard"` (`DifficultyType.Medium` also exists as a constant; BTD6Rogue).

### 3.4 Choosing the hero and loadout

- The selected hero for new games is `ProfileModel.primaryHero` (hero id, e.g. `"Quincy"`). Each map save also has its own `savedMaps[map].primaryHero` (Mod Helper [`Api/Internal/ProfileManagement.cs`](https://github.com/gurrenm3/BTD-Mod-Helper/blob/1ba9e4efa0f9563760db9d2cedbff857c5dea664/BloonsTD6%20Mod%20Helper/Api/Internal/ProfileManagement.cs)).
- Unlocked heroes: `ProfileModel.unlockedHeroes` (contains a hero name) or `Btd6Player.HasUnlockedHero(...)` (Mod Helper `TowerModelExt`).
- Hero select screen: `"HeroDetailsUI"` → `Il2CppAssets.Scripts.Unity.UI_New.Main.HeroSelect.HeroUpgradeDetails` with `heroButtons` (`HeroButton.heroModel.towerId`). Known methods: `BindHeroDetails`, `SortHerosByUnlockLevel`, `OnUpgradePanelScroll`, `Awake`.
- The game's "Select hero" handler name is **UNCONFIRMED**. Writing `primaryHero` directly is a preference, not progression, but it skips the game's own checks. Prefer clicking the screen's select button: find the `Button` at runtime and call `onClick.Invoke()`.
- In a match, the hero is per-player: `InGame.Bridge.players[InGame.Bridge.GetInputId()].hero` (UsefulUtilities `InGameHeroSwitch.cs`).
- "Loadout" in the sense of a tower skin or monkey team: out of scope here. **UNCONFIRMED**.

---

## 4. Continue, restart, quit, victory and defeat

### 4.1 Continuing a saved game

- Saves are keyed by map id: `Game.Player.Data.GetSavedMap(mapId, out MapSaveDataModel save)`, `save.IsCompatible()` (UsefulUtilities `SinglePlayerCoop.MapButton_Init`). Also `ProfileModel.savedMaps` (dictionary) and `ProfileModel.AllSavedMaps` (TimeMachine), plus `ProfileModel.RemoveSavedMap` (patched by CustomBossChallenge).
- A save model has `mapName`, `mapDifficulty`, `modeName` and `metaData` (boss-rounds `ContinueGamePanel_ContinueClicked`), plus `round`, `gameVersion`, `savedMapsId` (TimeMachine) and `primaryHero` (Mod Helper).
- Event and boss saves use a different save id: `DailyChallengeExtensions.GetContinueMapSaveId(ChallengeType)` (boss-rounds) and `InGame.instance.MapDataSaveId` (TimeMachine).
- The game's own UI path is `ContinueGamePanel.ContinueClicked()`, with `ContinueGamePanel.saveData` (boss-rounds patch, 2023; may have been renamed). Programmatic equivalent: `UI.instance.LoadGame(null, null, save, false, false)` (CustomBossChallenge). The UI path is preferred.

### 4.2 Restart

- `InGame.instance.RunRestart()` is what CustomBossChallenge's 2026 tests call, and it patches `InGame.RunRestart` to count restarts.
- Mod Helper patches `InGame.Restart` (Postfix → `OnRestart` hook), so both members exist. Which one shows the "are you sure" popup or charges anything is **UNCONFIRMED**. Prefer `RunRestart()` (current test evidence), or the pause screen's restart button.
- Detect when the restart is done: wait until `InGame.instance.bridge.Simulation.Pointer` changes (CustomBossChallenge `RestartTest`).

### 4.3 Quit to the menu

- `InGame.instance.QuitToMainMenu()`: knowledge-dumper comment: "what the pause screen home button does".
- `InGame.instance.ReturnToMainMenu()` returns a coroutine. Run it with `.StartCoroutine()` (Mod Helper `ModTest`, CustomBossChallenge; this is the safe path after v58.0).
- `InGame.instance.Quit()` (doombubbles/AutoEscape; patched by Mod Helper `InGame_Quit` → `OnMatchEnd`). Guard it with `!InGame.instance.quitting`.
- From the victory or defeat screen: `VictoryScreen.HomeClicked()` (NextLevelButton), or `SummaryScreen.homeBtn` / `CoopVictoryScreen.homeBtn` / `CoopDefeatScreen.homeBtn` (relay-log).

### 4.4 Victory and freeplay

- Hooks: `InGame.OnVictory` (Mod Helper Postfix → `OnVictory`).
- Screen: `Il2CppAssets.Scripts.Unity.UI_New.GameOver.VictoryScreen : SummaryScreen`, with `Open`, `ButtonsInteractive(bool)`, `freePlayBtn`, `homeBtn`, `HomeClicked()` (NextLevelButton, BTD6ReplayRecorder).
- Continue into freeplay: `victoryScreen.freePlayBtn.onClick.Invoke()`, only while `freePlayBtn.interactable`. The direct handler name is **UNCONFIRMED** (likely `FreePlayClicked`).
- Boss events have `BossVictoryScreen.Open` (CustomBossChallenge). Co-op has `CoopVictoryScreen`.

### 4.5 Defeat, and the Monkey Money continue

Screens in `Il2CppAssets.Scripts.Unity.UI_New.GameOver`:

- `DefeatScreen` (`Open`, `Awake`, `retryLastRoundButton`, `regularObject`)
- `BossDefeatScreen` (`retryButton`, `continueButton`, `retryCostTxt`, `continueCostTxt`, `continueDescTxt`, `canRetry`, `canContinue`, `GetRetryMmCost()`, `GetContinueMmCost()`, `commonPanel`)
- `CheckpointDefeatScreen.GetContinueMmCost()`
- `RogueDefeatScreen`, `FrontierDefeatScreen`, `CoopDefeatScreen`

Sources: RetryAnywhere, TimeMachine, CustomBossChallenge `Patches/ChallengePatches.cs`, BergsExtraBossPack, relay-log.

Defeat detection: `InGame.Lose` (RetryAnywhere targets it), or poll `InGame.instance.bridge.Simulation.GameOver`. Then `Object.FindObjectOfType<…DefeatScreen>()` (CustomBossChallenge `LoseAndOpenDefeatScreen`).

Cost: `InGame.GetCheckpointCost()` returns a `KonFuze` (an obfuscated number) for the regular continue (RetryAnywhere, which **modifies** it; we must only read it). Boss screens: `GetRetryMmCost()` / `GetContinueMmCost()`.

**Normal purchase flow:** invoke the screen's own button, e.g. `screen.retryButton.onClick.Invoke()` / `screen.continueButton.onClick.Invoke()`, exactly as CustomBossChallenge's `RetryTest` does. The game then charges MM and validates the balance itself. The regular `DefeatScreen`'s MM-continue button field name is **UNCONFIRMED**; `retryLastRoundButton` is confirmed.

Do **not** call `bridge.ContinueFromCheckpoint(save, new KonFuze(0), …)` or `bridge.ExecuteContinueFromCheckpoint(inputId, new KonFuze(), ref save, true, false)` (CustomBossChallenge, TimeMachine). Those take the cost as an argument, so calling them ourselves bypasses payment. That is a progression or currency manipulation and is out of scope.

---

## 5. Detecting the current mode

`ReadonlyInGameData` (`InGameData.CurrentGame`) members confirmed in 2025–26 code:

- `selectedMap`, `selectedMode`, `selectedDifficulty`
- `IsSandbox`
- `gameType` (enum `GameType`: `Standard`, `BossBloon`, `BossChallenge`, `Rogue`, `Frontier`, …)
- `gameEventId`, `bossData` (`bossRankedMode`, `bossBloon`, `spawnRounds`), `bossRushData`
- `dcModel` (`DailyChallengeModel`: `chalType`, `eventID`, `name`, `towers`, `startRules`, `disableMK`, `bloonModifiers`, `customMapModel`)
- `rogueData`, `frontierIngameData`
- `disableSaves`, `ArePowersAllowed()`, `IsCreationMode` (getter)
- `selectedCoopMode` (on `Editable`)

Sources: AutoEscape, TimeMachine, boss-rounds, CustomBossChallenge, CEditorBoss, RetryAnywhere, InstaMonkeyRework, UsefulUtilities, and the text-match search results in this research.

Also available:

- `InGame.instance.GameType`, `InGame.instance.SelectedMap/SelectedMode/SelectedDifficulty` (TimeMachine, NextLevelButton).
- `simulation.model.subGameType` (`SubGameType.Frontier`, `SubGameType.BossBloon`) (TimeMachine).
- `ChallengeType` values seen: `BossBloon`, `BossChallenge`, `UserPlay`, `CustomMapPlay`, `UserCreate`. The values for daily challenges, races, odyssey and CT are **UNCONFIRMED**. Log `dcModel.chalType` and `gameType` at runtime in each mode to fill in the table.
- `InGame.instance.IsCoop`, `InGame.instance.coopGame` (Mod Helper `InGameExt.IsCoOpReady`). Co-op bridge: `bridge.TryCast<NetworkedUnityToSimulation>()`. Spectating: `InGame.Bridge.IsSpectatorMode` (RetryAnywhere).
- `ProfileModel.mapInfo.GetMap(id)` returns per-map completion data.

Mod Helper's `SessionData.Instance.IsInRace / IsInPublicCoop / IsInOdyssey / IsPaused` are **Mod Helper's own heuristics**, not game state. `SessionData` is a plain C# class in `Api/Data/SessionData.cs`. Its flags are set when Mod Helper sees `MainMenuEventPanel.OpenRaceEventScreen`, `CoopQuickMatchScreen.Open`, `OdysseyEventScreen.Update` or `PauseScreen.Open/Close`. Mod Helper's `Game.CanGetFlagged()` = race || public coop || odyssey. They work as a "competitive or flaggable" warning signal. Pair them with `gameType`, `chalType` and `bossData.bossRankedMode`.

Suggested `get_game_mode` output:

```json
{ "map", "mode", "difficulty", "gameType", "subGameType", "chalType", "eventId",
  "isSandbox", "isCoop", "isRankedBoss", "isRace", "isOdyssey", "savesDisabled" }
```

Use it to warn, or block if the user chooses, when automation would play in races, ranked bosses, CT or public co-op. Those modes have leaderboards and can get an account flagged (Mod Helper `GameExt.IsAccountFlagged()` = `Btd6Player.IsFlagged`).

---

## 6. Profile and account data (read only)

Field names below come from EditPlayerData (`EditPlayerDataMenu.cs`, `UI/PlayerDataSetting.cs`, Dec 2026) and Mod Helper `ProfileManagement.cs`. Many values are `KonFuze`, an obfuscated number type: read `.Value`, `.ValueInt`, `.ValueLong` or `.ValueBool`.

| Data | Read expression |
|---|---|
| Monkey Money | `Game.Player.Data.monkeyMoney.Value` (Mod Helper `GameExt.GetMonkeyMoney`) |
| Knowledge points (unspent) | `Data.knowledgePoints` (KonFuze) |
| Owned MK | `Data.acquiredKnowledge` (contains knowledge name); `Btd6Player.HasKnowledge(name)`, `HasDisabledKnowledge(name)` (MegaKnowledge) |
| All MK definitions | `Game.instance.model.allKnowledge` (`.name`) |
| MK paid with points (vs. free) | `Data.paidForKnowledge` |
| Player XP / rank / veteran | `Data.xp.ValueLong`, `Data.rank.ValueInt`, `Data.veteranRank`, `Data.veteranXp`; rank table `GameData.Instance.rankInfo.GetRankInfo(i).totalXpNeeded`, `GetMaxRank()` |
| Unlocked towers | `Data.unlockedTowers`; `Btd6Player.HasUnlockedTower(id)` |
| Unlocked upgrades | `Data.acquiredUpgrades`; `Btd6Player.HasUpgrade(upgradeId)` |
| Tower XP | `Data.towerXp[towerId].ValueInt` (dictionary towerId → KonFuze) |
| Heroes unlocked | `Data.unlockedHeroes`; selected hero `Data.primaryHero` |
| Hero "levels" | No persistent hero XP exists; heroes level inside a match. `Data.analyticsKonFuze.basicStats.heroesPlacedByName` and `analyticsKonFuze.heroLevelsByName` are stats only |
| Powers inventory | `Btd6Player.GetPowerData(powerId)?.Quantity`, `IsPowerAvailable(powerModel)`; definitions `Game.instance.model.powers` (`PowerId`, `IsPowerPro`). Powers Pro tier: `Data.powersProSaveData.dataByPower[powerId].unlockedTier.ValueInt` |
| Insta Monkeys | `Data.instaTowers[towerId]` (list); `Btd6Player.GetInstaTowers(towerId)`, `GetInstaTower(towerId, tiers).Quantity`, `GetInstaTowerGroupQuanity(towerId)` (sic) |
| Trophies | `Data.trophies.ValueInt` |
| Map progress | `Data.mapInfo.GetMap(id)`, `.GetBestSocialRound(...)`, `IsMapUnlocked(id)` |
| Saves | `Data.savedMaps`, `GetSavedMap(...)` |
| Misc | `Data.continuesUsed`, `completedOdysseys`, `totalDailyChallengesCompleted`, `bossMedals`, `raceMedalData`, `seenEvents`, `Btd6Player.IsFlagged` |

**Read only, always.** EditPlayerData and Mod Helper show these fields are writable (`acquiredUpgrades.Add`, `towerXp[..].Value = t`, `monkeyMoney.Value += …`, `GainTrophies`, `mapInfo.UnlockMap`, `ConsumeInstaTower`). The MCP must never expose any such write. Also never call `Btd6Player.Save()` / `SaveNow()`. Let the game save after its own flows.

### Current events

Two sources:

1. **Ninja Kiwi Open Data API** (official, public, no auth). I checked it with curl on 2026-12-19:
   - `https://data.ninjakiwi.com/btd6/races`
   - `/btd6/bosses` (`bossType`, `scoringType`, `start`/`end` in epoch ms)
   - `/btd6/ct` (tiles, leaderboards)
   - `/btd6/odyssey` (`metadata_easy/medium/hard`)
   - `/btd6/challenges` → `filter/daily`, `newest`, `trending`
   
   Each returns `{error, success, body:[…]}`. The TypeScript server can call these directly, with no game hooks. This is the recommended source for "current events".
2. In game: `MainMenuEventPanel` (`OpenRaceEventScreen`, `CreateBossIcon`, `Refresh`) and `Btd6Player.HasNewBossRushEvent` (UsefulUtilities `ClearAlerts`). There is no confirmed open-source "list active events" API. **UNCONFIRMED.**

---

## 7. Normal purchase flows (the game's own validated path)

Principle: **drive the game's own UI controls**. Open the screen, select the item, then either `Button.onClick.Invoke()` the game's buy/acquire button, or call the exact method that button's handler calls. Then handle the confirmation popup with `OKClicked()`. Doing this keeps the game's cost, currency check, prerequisite check and save path, and leaves an audit trail. We never write profile fields.

CustomBossChallenge's tests already drive the game this way (`screen.retryButton.onClick.Invoke()`, `popup.OKClicked()`).

| Purchase | Screen / classes (confirmed) | Trigger | Confidence |
|---|---|---|---|
| Unlock an upgrade with tower XP | `Il2CppAssets.Scripts.Unity.UI_New.Upgrade.UpgradeScreen` (`Open`, `Close`, `UpdateUi`, `PopulatePath`, `PopulateParagon`, `ResetUpgradeUnlocks(UpgradeDetails[])`, `SetIapButtons`), `UpgradeDetails` (`upgrade`, `hasUpgrade`, `SetLocked()`, `OnPointerEnter`), `SelectedUpgrade` (`selectedDetails`/`SelectedDetails`, `isParagon`, **`aquireButton`** (sic), `UpdateButtonState`). Sources: PowersInShop `Patches/UiPatches.cs`, Mod Helper patches, PathsPlusPlus, AbilityChoice | Select the `UpgradeDetails` for the upgrade (simulate the click, or the selection method, **UNCONFIRMED** name), then `selectedUpgrade.aquireButton.onClick.Invoke()`; then confirm any popup | Button confirmed; selection method UNCONFIRMED |
| Buy Monkey Knowledge with points | Menu `"KnowledgeMainUI"` → `Il2CppAssets.Scripts.Unity.UI_New.Knowledge.KnowledgeMain.OpenPage(int category)` → `KnowledgeSkillTree` (`BtnClicked(KnowledgeSkillBtn)`, `currSelectedBtn`, `UpdateSelectedSkill`, `UpdateButtonStates`, `EnableDisableKnowledge` (enable toggle, not purchase)); `KnowledgeSkillBtn` (`knowledgeID`, `ClickedEvent`, `SetState(KnowlegdeSkillBtnState.Purchased …)`). Sources: knowledge-dumper, MegaKnowledge `KnowledgeMenu.cs` | `tree.BtnClicked(btn)` to select (this is the game's own click delegate), then invoke the selected-panel's purchase button. **Its field name is UNCONFIRMED**; find it at runtime as the active `Button` in the selected panel | Selection confirmed, purchase button UNCONFIRMED |
| Toggle owned MK on/off | `KnowledgeSkillTree.EnableDisableKnowledge()` | Not a purchase, just a preference. Allowed but optional | Confirmed |
| Buy powers / insta packs with MM | In game: `PowersMenu` (`InGame.instance.playerContexts[0].powersMenu`, `Il2CppAssets.Scripts.Unity.UI_New.InGame.RightMenu.Powers`), `StandardInstaTowerButton` (InstaMonkeyRework). Main-menu powers shop screen: **UNCONFIRMED** | Invoke the shop item's buy button + popup OK | UNCONFIRMED |
| Unlock a hero with MM | `HeroUpgradeDetails` (`"HeroDetailsUI"`) | Invoke the hero screen's unlock/buy button + popup OK; the button field name is **UNCONFIRMED** | UNCONFIRMED |
| Continue after defeat with MM | `DefeatScreen` / `BossDefeatScreen` / `CheckpointDefeatScreen` | `continueButton` / `retryButton` `.onClick.Invoke()` (boss); regular screen's MM continue button **UNCONFIRMED**; cost via `InGame.GetCheckpointCost()` | Boss confirmed |
| Unlock tower with XP | `Data.selectedTowerForUnlockProgression`, `towerUnlockProgresses` exist (EditPlayerData). The flow is **UNCONFIRMED** | – | UNCONFIRMED |

**Resolving the UNCONFIRMED button names without decompiling.** Add a debug-only MCP tool, `ui_inspect`. It lists the active `UnityEngine.UI.Button`s under the current menu's root: GameObject path, `interactable`, and visible `NK_TextMeshProUGUI`/`TextMeshProUGUI` text (relay-log and ReplayRecorder already walk `GetComponentsInChildren<…>` this way). A generic `ui_click(path)` then invokes `onClick`. This runtime introspection of our own game session reproduces no game code. For the purchase tools, pin each button by GameObject path, check that the currency on screen and the profile value change by the shown cost, and fail closed if the layout differs from what we expect after an update.

The MCP's own safeguards:

- Show the cost (read from the screen's cost text or the model).
- Show the current balance (section 6).
- Honour the user's optional "require confirmation" setting.
- After the purchase, re-read the profile and report the change.

---

## 8. Proposed C# surface (sketch)

```csharp
// all on main thread via a coroutine queue
IEnumerator EnsureMainMenu();            // ModTest/CustomBossTest pattern + v58 workaround
IEnumerator StartGame(string map, string difficulty, string mode, bool allowOverwriteSave);
IEnumerator ContinueSavedGame(string map); // GetSavedMap + IsCompatible -> ContinueGamePanel or LoadGame(…, save, …)
IEnumerator Restart();                     // InGame.instance.RunRestart(); wait for new Simulation pointer
IEnumerator QuitToMenu();                  // ReturnToMainMenu().StartCoroutine()
IEnumerator VictoryFreeplay();             // VictoryScreen.freePlayBtn.onClick.Invoke()
IEnumerator DefeatChoice(string choice);   // retry/continue/home buttons, cost from GetCheckpointCost/Get*MmCost
GameModeInfo GetGameMode();                // §5
ProfileSnapshot GetProfile();              // §6, read-only
PopupInfo GetPopup(); void AnswerPopup(bool ok);
IEnumerator Purchase(PurchaseKind kind, string id); // §7, UI-driven
```

---

## Open questions

1. What the 4th and 5th `bool` parameters of `UI.LoadGame(...)` and the 6th of `LoadGameEnumerator(...)` mean, and what `SetupNormalGame`'s second argument is.
2. Whether `ModeScreen.OnModeSelected(modeType)` still exists in v58.2, and whether it shows the "overwrite save?" popup.
3. `InGame.Restart()` vs `InGame.RunRestart()`: which one shows the confirm popup, and whether either costs anything.
4. Field names of the regular `DefeatScreen`'s MM continue button, and the `VictoryScreen` freeplay handler method.
5. Purchase button or handler names on the MK tree (selected panel), the hero unlock, the main-menu powers and insta shop, and the upgrade-screen selection method. Plan: use runtime `ui_inspect` to resolve them.
6. Menu names for the upgrade screen, powers shop and store, and their open-data arguments.
7. `ChallengeType` / `GameType` values for daily challenges, races, odysseys, CT and boss rush. Log them at runtime in each mode.
8. Field name for a map's difficulty category in `mapSet.Maps.items`.
9. Whether there is an in-game "active events" model, or whether we rely on the NK Open Data API only.
10. Whether starting a new non-sandbox game on a map with a save silently overwrites it or prompts. The dumper only implies the risk.
11. How a hero is selected through the game's own UI (the name of the "Select" button's handler), versus writing `primaryHero`.
