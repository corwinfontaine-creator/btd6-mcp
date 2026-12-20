# 07 - What the live spike proved (2026-12-19)

A throwaway mod (`PROTOTYPE-HttpSpike`, kept on the `prototype/http-spike` branch, not on `main`) ran in BTD6 58.2.12456 with MelonLoader 0.7.3 and Mod Helper 3.6.15. It also used a throwaway tool that printed method signatures from the generated interop assemblies. That output stayed on the author's machine and is not committed (ADR 0006). Everything below was observed, not inferred.

## Settled

- **HttpListener works** on `http://127.0.0.1:7643/` for a normal (non-admin) user, from one background thread started in `OnApplicationStart`. The `TcpListener` fallback is not needed on this machine. Keep it as a fallback.
- **The job queue works as ADR 0003 describes.** The HTTP thread was managed thread 23 and the jobs ran on thread 1, the main thread. Draining in `OnUpdate` with a 4 ms budget gave sub-frame latency.
- **Screenshots:** `ScreenCapture.CaptureScreenshotAsTexture()` in a coroutine after `WaitForEndOfFrame`, then `ImageConversion.EncodeToPNG`. Under D3D12 this returns the full 2560×1440 frame, right side up, with the HUD. A PNG was 3.7-6.3 MB and took 0.4 s. Use JPEG for the bridge. This is the primary capture path, not a fallback.
- **Starting a match from the main menu:** `PopupScreen.HideAllPopups`, then `MenuManager.CloseAllMenus`, then wait until not transitioning, then 1 s, then `InGameData.CreateNewInstance` and `SetupNormalGame(map, null)`, then set `selectedMap`/`selectedDifficulty`/`selectedMode`, then `UI.instance.LoadGame(null, null, null, true, false)`. Monkey Meadow's id is `Tutorial`. The menu name on the main menu is `MainMenuUi`.
- **Placement:** `CreateTowerAt(inputId, pos, model, ObjectId.Invalid, isInstaTower: false, callback, ignoreInventoryChecks: false, ignorePlacementChecks: false, isEditorTower: false, costOverride: -1, deductCash: true, frontierId: -1)`. Placement on the track calls back `false` and charges nothing. Placement on grass calls back `true` and charges the difficulty price. `CanPlaceTowerAt(pos, model, inputId, ObjectId.Invalid)` agreed with the callback both times. The match `GameModel` already holds difficulty prices: a Dart Monkey on Easy cost 170.
- **Upgrades:** `UpgradeTower(inputId, id, pathIndex, nonUpgradeCashInvestment: 0, callback)`. Path index 2 is the bottom path. When cash ran short, the callback was `false` and nothing was charged.
- **Round numbers:** `GetCurrentRound()` and `GetEndRound()` are both 0-based (Easy reports end 39 for 40 rounds). Show both as +1.
- **Mode facts:** in a standard Easy game, `CanGetFlagged()` is `false` and `IsAccountFlagged()` is `false`.
- **The interop has these member families** (checked by name):
  - Bridge-level targeting: `ApplyTargetTypeData`, `SetNextTowerTargetType`, `ClearTargetTypeData`.
  - Abilities: `ActivateAbility(inputId, abilityId)`, `ApplyAbilityCustomInputData`, `GetAllAbilities(inputId, includeOwnedByOtherClients)`.
  - Powers: `ActivatePower`, `CheckAndConsumePower`, `GetPowerInventoryRemaining`.
  - Heroes: `PurchaseHeroLevelUp` and `PurchaseMaxHeroLevel`, the cash-charging Player Path. `UpgradeHeroToLevel` is not used.
  - Corvus: `ActivateCorvusSpell`, `GetCorvusSpellStatus`.
  - Geraldo: `GetGeraldoShopInventory`, `CheckGeraldoPurchaseLocation`, `PurchaseGeraldoItem`.
  - Input modes: `InputManager.PrimePower`, `PrimeInsta`, `PrimeTowerShopItem`, `CreatePlacementTower(pos)`, `TryPlace()`.
  - Match: `InGame.RunRestart`, `QuitToMainMenu`, `ReturnToMainMenu`, `IsCoop`, `GetWorldFromPointer`.

## Traps found

- Reads outside a Match used to answer with empty lenses (`get_map` on the title screen said "Map undefined: 0 Placement Areas"). The in-Match lenses now answer `wrong_screen` outside in_match, victory and defeat.
- Ninja Kiwi's open data lists races weeks ahead: `get_current_events` must split "running now" (start <= now < end) from "coming up".

- `GameExt.IsAccountFlagged(Game)` throws `NullReferenceException` on the title screen, before the profile loads. Guard every profile read on screen state.
- The Unity `position` of a tower's simulation object is 3D. The board's y is not `position.y`, which read 0 for a tower placed at y = -40. Read the simulation's own 2D position. The live conformance run must check that a placed tower reports the coordinates it was placed at.
- On the first launch with mods, the title screen leads to Ninja Kiwi's **"Modded Client"** popup (Continue / Logout / Close Game). It is a decision about the player's account (an **Account Decision**). The mod never presses it on its own: it is reported as `unexpected_popup` with `accountDecision: true`, and it blocks every Action. Live conformance on 58.2 showed that refusing it outright dead-ends every session after a launch, so `press_popup` (`dismiss_popup`) presses it only with `userDecision: true`, after the user chose the button; without it the answer is `confirmation_required` (`reason: "account_decision"`). The button is pressed through `popup:<label>`, not a GameObject path.
- Clicking the title screen's START needs real input, because a background click into the Unity window is refused. The mod needs a title-screen-to-main-menu primitive that goes through the game's own handler, or the user presses START.
- **Loads take seconds, not frames.** On 58.2, `continue_save` from the main menu and `start_match` right after the title screen's START took 2-10 s (hundreds of frames) to reach the Match; the `LoadMatch`/`ContinueSave` receipt only settles once `LoadGame` is called, after `CloseAllMenus`, the transition and the 1 s pause. Waiting 30 frames for the receipt failed a load that was going fine. The Match-flow Plans now wait on the Screen until their own deadline, and the title load can raise the Modded Client popup part-way through (reported as `unexpected_popup`, `accountDecision: true`).
- **An unknown menu name hangs the menus.** A quote-only `purchase` of a Power opened the placeholder menu name `StoreMenu`. `MenuManager` took it as its current menu and stayed `IsTransitioning` for ever (the screen lens read `store`, by substring, with `transitioning: true` on every read; the ui lens showed only `/Canvas/ForegroundScreen/CashInfo/MoreBtn/Button`), so every later Plan answered `not_settled` until the game restarted. Menu Plans now close the menus back to the main menu when a menu has not settled within 5 s, only pinned names are opened, and the screen lens maps names exactly.
- **A Profile level-up pauses the Match behind pages that are not popups** (live, 58.2). When the Profile ranked up mid-Match the game showed `/LevelUpCanvas/LevelUpScreen`, outside `PopupScreen`, with one button (`NextBtn`): the mod now reports it as the popup "Level Up" (button Next). After Next a second page, "1 Monkey Knowledge Point!", has no Button at all (`ui_inspect` found none under `/LevelUpCanvas`); a player clicks anywhere to close it. The mod did not report it, the game stayed paused, and `start_round` ended in a bare 30-frame `wait_timeout`. The interop names each page's class, all `GameMenu`s in `Il2CppAssets.Scripts.Unity.UI_New.LevelUp`: `LevelUpScreen` (`Open`, `OpenNextUnlockScreen`), `LevelUpKnowledgeScreen` (`OnClick()`, `Close()`, `knowledgeCount`), `LevelUpMonkeyMoneyScreen` (`OnClick()`) and `TowerUnlockScreen`. The mod reports an active `LevelUpKnowledgeScreen` under `/LevelUpCanvas` as the popup "Monkey Knowledge Point" (and `LevelUpMonkeyMoneyScreen` as "Level Up Monkey Money") with the one button Continue, and `dismiss_popup {"button":"Continue"}` runs the page's own `OnClick()` (capability `prim.PressButton.level_up_pages`). Another active page of the canvas is reported as "Level Up" with the buttons it shows; with none, `dismiss_popup` refuses it unpressed (`ui_changed`) and the user clicks through it. A timeout with a popup open now names it and its `dismiss_popup` call. A timeout with a popup open lists every button without picking one; under an Account Decision it says to ask the user, and when `dismiss_popup`'s own press did not close the page it says so (`details.popup.pressed`) and asks the user to click through it. **Seen live later (58.2, round 99 of a CHIMPS Match):** the knowledge page is not under `/LevelUpCanvas` at all but on its own canvas, `/LevelUpKnowledgeUnlockCanvas/LevelUpKnowledgeUnlockScreen`, whose one full-screen Button is `Click`; a single click on it closed the page and the Match went on. The mod now looks there first. **Unverified live:** that `OnClick()` is what the game's own click runs and closes the page, the Monkey Money page's text, and when the Knowledge Point is granted (FakeWorld grants it at the level-up, before the pages). **Check in the next live conformance run, before release:** that `/LevelUpCanvas` keeps no `GameMenu` active when no page is showing, since the generic "Level Up" fallback would then block every Action, LoadMatch and ContinueSave (after Next, live, `LevelUpScreen` did go inactive).
- **A taken Tier 5 reads as locked** (live, 58.2, protocol 1.4). The game allows one Tier 5 per Upgrade Path per Tower Type per Match. With one Bomb Shooter at MOAB Eliminator (middle Tier 5), `get_tower` on a second Bomb Shooter at Tier 4 showed "middle 4 → 5 'MOAB Eliminator' 28,080 (locked)": the reason came from `UnityToSimulation.IsUpgradeLocked`, which `TowerLens` checks before `IsUpgradeBlocked`, so the game reports a taken Tier 5 the same as a Profile lock. Core (`TierFiveRule`) now reports a refused step to Tier 5 that another Tower of the Tower Type holds as `tier5_taken`, naming that Tower (`heldBy`), whether the game said locked or blocked.

## Menu names

Status: **unverified-live** unless marked otherwise. Pinned 2026-12-19 from primary sources; a live run must confirm each one (`GetCurrentMenuName()` on the Screen) before it counts as proven. The game's own constants live in `Il2CppAssets.Scripts.SceneNames` (one static string property per menu; checked by name with the signature printer against the 58.2 interop, values not read). Mod Helper compares those constants with `MenuManager.GetCurrentMenuName()` (`RoundSetChanger.ShowOnMenus`), so a menu's name is its `SceneNames` value.

| Screen | Menu name | Opened by name? | Sources |
|---|---|---|---|
| main_menu | `MainMenuUi` | no (reached by START, `CloseAllMenus`) | **verified live** (this file); Mod Helper `Api/Testing/ModTest.cs` `MainMenuScene` at gurrenm3/BTD-Mod-Helper@1ba9e4e; knowledge-dumper `Mod.cs` |
| monkey_knowledge | `KnowledgeMainUI` | yes | Antonzlo/btd6-knowledge-dumper@2d1fb0e (2026-12-02) `Mod.cs`: `Menus.OpenMenu("KnowledgeMainUI", null, false)` from the main menu; `SceneNames.KnowledgeMainUI` |
| hero_select | `HeroDetailsUI` | yes | **verified live** (58.2, see "The hero select Screen" below); knowledge-dumper `Mod.cs`: `Menus.OpenMenu("HeroDetailsUI", null, false)`, buttons `HeroUpgradeDetails.heroButtons`; `SceneNames.HeroDetailsUI` |
| mode_select | `ModeSelectUI` | no (needs Map and Difficulty picked first) | knowledge-dumper `Mod.cs` (sets `selectedMap`/`selectedDifficulty`, then opens it); Mod Helper `UI/Modded/RoundSetChanger.cs` `SceneNames.ModeSelectUI` |
| difficulty_select | `DifficultySelectUI` | no | Mod Helper `RoundSetChanger.cs` `SceneNames.DifficultySelectUI` |
| map_select | `MapSelectUI` | no | Mod Helper `Api/UI/MapSelectUI.cs` (`SceneManager.GetSceneByName("MapSelectUI")`); `SceneNames.MapSelectUI` |
| store | `StoreUI` | no | `SceneNames.StoreUI` only. The game opens its store through `MenuManager.OpenStore(StoreCategoryFilter, selectedProductId, failureCallback)`; no source opens it by name, and none says where Powers and Insta Monkey packs are sold for Monkey Money (Mod Helper maps `InstaPowersCollectionScreen` to `SceneNames.InstaPowersCollectionUI`, a collection screen) |
| other_menu (upgrades) | `TowerUpgradesUI` | no | `SceneNames.TowerUpgradesUI` only; no source opens it |

What the mod does with this (`UiPaths.MenuForScreen`, `UiPaths.OpenableScreens`, Probe):

- `prim.OpenMenu.<screen>` is ok only for `monkey_knowledge` and `hero_select`, and GameWorld also refuses a name that differs from the live `SceneNames` value. Every other Screen is degraded, so no Plan opens it.
- **No shop or buy-button path is pinned.** Neither Mod Helper nor MegaKnowledge (doombubbles/MegaKnowledge@aa178af, `KnowledgeMenu.cs`: selection through `KnowledgeSkillTree.BtnClicked`, no buy button) nor knowledge-dumper presses a purchase button, so `prim.PressButton.shop_<kind>` is degraded for all six kinds (`monkey_knowledge`, `hero`, `tower`, `upgrade`, `power`, `insta`), as are `prim.PressButton.hero_skin` (`choose_hero` with `skin`) and `prim.PressButton.defeat_continue`. `prim.PressButton.hero_select` is pinned live (below). Those Plans answer `unsupported` before touching the game. Pin each with the debug `ui_inspect` lens on a live run, then drop its degraded entry.
- Recovery from a menu that never settles: `CloseMenus` force-closes the stuck menu (`MenuManager.ForceCloseMenu(name, true)`, present in the 58.2 interop) and calls `CloseAllMenus()`, the knowledge-dumper's way back to the main menu (`ToMainMenu`). Mod Helper's `ModTest.EnsureOnMainMenuWithNoPopUps` waits for the transition and then calls `GoToMainMenu()`. The stuck case has not been replayed live.

### The hero select Screen (live, 58.2, `ui_inspect` on `HeroDetailsUI`)

- **Every Hero tile has the same path**, `/Canvas/HeroDetailsScreen/LeftSideGroup/VerticalGroup/HeroSelectButtons/SelectHero/Heroes/HeroBtn(Clone)`, for all 20 tiles, and their labels are prices ("5,000") or `HeroBtn(Clone)`. A tile cannot be pressed by path.
- The mod presses a tile through the reserved path `hero:<towerId>` (`UiPaths.HeroTile`). GameWorld finds the tile in the game's own `HeroUpgradeDetails.heroButtons` (a `List<HeroButton>`) by `HeroButton.HeroId`, and runs that tile's own `Button.onClick`, or `HeroButton.OnClick()` when the tile has no Button. Members checked with the signature printer against the 58.2 interop: `HeroUpgradeDetails.heroButtons`, `HeroUpgradeDetails.HeroButtonClicked(String heroId)`, `HeroUpgradeDetails.SetAndSaveHero()`, `HeroUpgradeDetails.selectButton`, `HeroUpgradeDetails.selectButtonText`, `HeroButton.HeroId`, `HeroButton.OnClick()`, `HeroButton.heroModel` (`HeroDetailsModel`, a `TowerDetailsModel` with `towerId`), `HeroButton.hasPurchasedHero`. The tile's click wiring itself is unverified-live (pressing a tile by `HeroId` has not been replayed yet). Only a Button on the tile itself is pressed: a Button found among its children could be another control.
- After a tile is pressed, the detail panel shows the select button at `/Canvas/HeroDetailsScreen/HeroSelectCosts/SelectHero` (`UiPaths.HeroConfirm`), labelled **"Select"**, for a Hero that is not the selected one. Pressing it selected Obyn live; Back (`/Canvas/ForegroundScreen/Back/Back`) then returned to the main menu.
- **For the selected Hero there is no select button** (live, 58.2, 2026-12-20, protocol 1.6): `choose_hero {"hero":"Quincy"}` pressed Quincy's tile and Select, and the game selected Quincy (the screenshot showed "Selected" under Quincy), but `ui_inspect` of `/Canvas/HeroDetailsScreen/HeroSelectCosts` then listed 0 Buttons. "Selected" is separate text (the interop has `HeroUpgradeDetails.selectedText` beside `selectButton`). So the 1.6 Plan, which waited for the button to read "Selected", timed out with "Timed out waiting for the game to show the Hero as selected." after a successful selection, and choosing the Hero already selected timed out waiting for the button at all. An earlier note here said the button reads "Selected"; that was wrong.
- **The Profile's Selected Hero is `ProfileModel.primaryHero`**, a `String` (signature printer over the 58.2 interop: `ProfileModel` has `primaryHero` and `secondaryHero`; `Btd6Player` has no selected-hero member besides `GetSelectedHeroSkin()`). It holds a Hero's tower id: Mod Helper 3.6.15's `ProfileManagement.CleanProfile` reads it and resets it to the literal `"Quincy"` when it names a Hero that no longer exists (found by scanning `Btd6ModHelper.dll`'s IL for `get_primaryHero`/`set_primaryHero` and its string literals; nothing decompiled or committed). The profile lens reports it as `selectedHero` from protocol 1.7. Probe checks it as its own capability, `lens.profile.selected_hero`, so a game build without it loses only `selectedHero` and `choose_hero`'s Profile proof, not the rest of the Profile. Its value after a live `choose_hero` has not been read yet.
- `choose_hero` (protocol 1.7) presses the tile; if the Profile's Selected Hero already is that Hero it is done (`alreadySelected: true`) without pressing anything else. Otherwise it waits for the select button, presses it only when it reads "Select" (any other label is refused as `ui_changed` without pressing), then waits until the Profile's Selected Hero is that Hero (`confirmedBy: "profile"`). When the profile lens or `lens.profile.selected_hero` is degraded it waits instead for the select button to go away (`confirmedBy: "select_button_gone"`, a weaker sign), and a Hero showing no select button is not claimed as selected. A locked Hero's tile is refused as `locked` without pressing: GameWorld asks `Btd6Player.HasUnlockedHero`, the same check the `tower_types` lens reads, and FakeWorld refuses it alike. What the game itself does when a locked tile is pressed is unverified-live.
- `prim.PressButton.hero_select` is not degraded. The first live `choose_hero` (protocol 1.6, above) pressed Quincy's tile by `HeroId` and the select button, and the game selected Quincy; only the Plan's confirmation was wrong. The 1.7 confirmation through `primaryHero`, and the already-selected path, are still to be run live. The account now has Quincy selected, so the live replay of `edge-menus-and-saves` needs another Hero selected first (its step note says so).
- Skin buttons were not pinned: `prim.PressButton.hero_skin` stays degraded and `choose_hero` with `skin` answers `unsupported`.

## Live conformance, 2026-12-19 (mod 0.1.0, protocol 1.2, BTD6 58.2.12456)

`pnpm conformance:live` passed **24 of 24** steps through the real MCP server, from the main menu:
- start a Match on Monkey Meadow (Easy) and read it;
- list Tower Types with Difficulty prices;
- `check_placement` on the Track: refused, with nearest valid spots;
- `place_tower` on the Track: refused, with the same spots;
- place at a nearest valid spot. The reported position equals the requested one, so the Unity `position.y` trap is fixed;
- upgrade to 0-0-2 (245 Cash);
- `get_tower`: real upgrade names and prices, and `cannot_afford` reasons;
- set Targeting to Strong;
- a screenshot whose World Position grid lands on the towers within about 15 px;
- `play_round` twice, once on fast forward (Cash 235 → 356 → 493, no Lives lost);
- sell (refund 291), `get_map` (11 Placement Areas, 1 Track), `restart_match` (a new Match id), `quit_to_menu`;
- read the Profile, and the current events (running now and coming up, from Ninja Kiwi's Open Data API);
- `purchase` (quote only): answered `unsupported` honestly and touched nothing.

Also confirmed in earlier runs the same day:
- **The title screen:** it is reported as `title`. `start_match` presses START through `TitleScreen.OnPlayButtonClicked()`.
- **The Modded Client popup:**
  - It appears on top of the post-START loading Screen and **pauses the load until it is answered**.
  - It ends `start_match` as `unexpected_popup` with `accountDecision: true`.
  - `dismiss_popup {button, userDecision: true}` presses it mid-load, and the game reaches the main menu.
- **Saves:** `continue_save` resumed a saved Match. `start_match` refused to overwrite a save without `onSave: "overwrite"`.
- **Long loads:** they take several seconds. Menu Plans now wait for the Screen, not the receipt.
- **An unknown menu name:** opening one (the old placeholder `StoreMenu`) left the game "transitioning" for good, until a restart. Menus are now opened only by sourced names, with a recovery step.

Not yet verified live, and degraded until it is:
- every Purchase kind, `continue_after_defeat`, and `choose_hero`'s 1.7 confirmation by the Profile's Selected Hero (its tile and select button worked live in 1.6; `skin` is still degraded);
- Ability Targets: position degraded (Tower, with Overclock, passed live on 2026-12-20; see below);
- Powers and Insta Monkeys (prime, then commit);
- Hero Panels;
- recovery from a stuck menu.

## Heroes in live play, 2026-12-19 (protocol 1.3, BTD6 58.2, Hard CHIMPS, Quincy level 16)

- **A Hero's Tower model carries its Hero Level as the top Tier.** Read as Tiers, Quincy at level 16 came out as `16-0-0`, with a "top 16 → 17" upgrade costing 0. From protocol 1.4 a Hero reports Tiers `0-0-0`, a `level`, no Upgrade Paths and no next prices.
- **The game answers Hero Panel reads for every Hero.** `GetGeraldoShopInventory` returned Geraldo's whole stock and `UpdateTsmThemeInfo` returned `ZephyrStance` for Quincy, who has neither (Geraldo was not even unlocked). `ZephyrStance` is the `TSMThemeZephyrSense` toggle of the `ZephyrSenseToggle` tower behaviour, not a Quincy control. The shop is now listed only for Geraldo, and selection-menu entries only for a Hero whose model names a theme of its own (`towerSelectionMenuThemeId`, not the default). That second gate is not yet verified live.
- **`level_up` works for every Hero:** it bought Quincy 16 → 17 for 6,590 Cash.
- **Ability ids are model names** (`AbilityModel_StormOfArrowsAbility`); `use_ability` now also returns the display name `get_tower` shows.

- **choose_hero confirmed live** (58.2, 2026-12-20): with Quincy selected, `choose_hero {"hero":"Obyn"}` pressed the tile and Select, and the Profile's `primaryHero` read Obyn within the wait ("Hero for new Matches: Obyn Greenfoot."). Again with Obyn already selected it answered at once with `alreadySelected` ("already the Selected Hero."). `get_profile` showed "Selected Hero: Obyn Greenfoot". The same build passed the 24-step walkthrough.

## Ability Targets (2026-12-20, protocol 1.8)

Live on 58.2, Overclock of an Engineer Monkey 0-4-0 was refused: `get_tower` said "needs at", and `use_ability` with `at` on a Druid's position was refused. The refusal came from the mod, before anything reached the game. A static read of the 58.2 interop (signatures and disassembly, kept off the repo, ADR 0006) showed why:

- A targeted **Ability** is not fired by `UnityToSimulation.ActivateAbility`. Its button runs `AbilityButton.CheckAndActivateAbility(alty, inputManager)`, which asks `InGame.GetCustomInputAbility(im, alty, true)` for a `CustomInput` (for Overclock, `OverclockInput`) and calls `InputManager.PrimeCustomInput(ci)`. `CheckPrimes` enters the custom mode on the next `Update`.
- The click runs `InputManager.CursorUp()`, which hands the cursor to `customInput.CursorUp(pos, inWorld)`. `OverclockInput.CursorUp` picks the Tower under the cursor (`GetSelection`), checks it against `OverclockCIData.validTowerIds` and the Paragon rule (a refusal shows the banned message and leaves the mode open), then commits with `ApplyCustomInputData(inputId, {objectIdValue = target})` and `ExitCustomMode()`.
- So Overclock's **Ability Target** is a **Tower**, and the target check exists only in the UI; the sim does not repeat it.

What the mod does now (`PrimeAbility`, then `Commit`, research §4 Q4): presses the Ability through `CheckAndActivateAbility` with any `AbilityButton` instance, then runs the custom-mode part of `CursorUp` with `cursorPositionWorld` set to the target (the target Tower's position for `onTower`). `CancelPrime` exits the mode. The tower lens reads the class with `GetCustomInputClass(true)`, as the button does, and the valid Tower Ids from `GetCustomInputData()` when it is `OverclockCIData`, less the Paragons that `OverclockInput.CursorUp` refuses after the list check (`IsParagon` and not `isParagonMode`). An Ability counts as ready only when `IsReady`, not `IsActive` and `CanUseAbility()`, the button's own checks. After the click the mod reads back which Tower the sim took as the target (`TapTowerAbilityBehavior.selectedTower`) and reports only that.

Read statically in the same pass (static, not live): `DoorGunnerInput` has no `CursorUp`; it picks its Tower in `CursorDown` (`CheckForSelectedTower`), which Commit does not run, so it is mapped `other`. `AmbushTech`'s `GetCustomInputClass` is null unless a flag is set, so its press goes through `ActivateAbility`, and then the sim opens a **Targeting Mode** itself (`PerformCustomUIAction`, `PrimeCustomAbilityInput`). No Plan owns that mode, so the mod closes such a mode (`ExitCustomMode`) before its next prime.

**Live, 2026-12-20 (BTD6 58.2, protocol 1.8, Medium Deflation on Monkey Meadow, Engineer 0-4-0 #393, Druid #416, a Super Monkey as defender): `pnpm conformance:live abilities` passed, 11 passed, 0 failed, 0 skipped.** It proved:
- **A freshly bought Ability starts cooling down, and its cooldown ticks only while a Round runs.** Overclock (45 s) read "cooling down (14.9 s)" right after the upgrade, about a third of its cooldown, and stayed there between Rounds; started Rounds took it down in 5 s steps. FakeWorld now believes both (`AbilitySpec.StartCooldownFraction`, 1/3 by default; cooldowns tick only while a Round runs and no popup pauses it). Readiness is checked before the Ability Target, so a not-ready Overclock answers `not_ready` whatever target is passed.
- With no Tower selected, the press through any `AbilityButton` opens the targeting mode: no target is refused by the mod naming the valid Towers (`#393, #416`; the owner is valid), a click on empty grass is `invalid_target` with the Ability still ready, the cancel leaves no open prime, and `place_tower` works right after.
- `onTower: 416` fired Overclock on the Druid, and the Ability started its cooldown (44.7 s).
- `at` just off the Druid (3, 2 board units away) put Overclock on the Druid. `use_ability` resolves the display name `"Overclock"` as well as the model id `AbilityModel_Ability` (the generic model name Overclock's id is).
- **The target read-back.** `Simulation.factory.Get<TapTowerAbilityBehavior>()` returned an empty list (the factory holds root objects, not Ability behaviours), so the first live run had no `onTower`. With a round running, the game closed (crashed) twice just after the read-back asked the factory for a behaviour type (`Overclock`, then `TapTowerAbilityBehavior`), and not once since the read stopped asking. The Ability's own behaviours are in `Ability.createdBehaviors` (for Overclock: `Overclock`, then `CreateSoundOnAbility`); `Overclock` derives from `TapTowerAbilityBehavior`, and after the click its `selectedTower` (and its own `selectedTowerId`) was the Druid. The mod now reads it there. The positive signal that the buff landed: the Druid's sim Tower was `mutatedWith` `Overclock` (`OverclockModel.mutatorId`), and no other Tower was.

Still unverified live: that `BloodSacrificeInput`, `TechBotInput` and `TechBotUnlinkInput` take a Tower like `OverclockInput`; a press while the Ability `IsActive`; closing a **Targeting Mode** the game opened itself; a popup or the Level-up Overlay holding back the queued `ApplyCustomInputData`; that `GetCustomInputData()` has no side effects (none was seen).

**Before that run**, the list to check with `pnpm conformance:live abilities` (Medium Deflation, an Engineer 0-4-0 and a Druid) and record here:
- that an `AbilityButton` instance exists with no Tower selected, and that `CheckAndActivateAbility` reads nothing from `this` on its targeted branch (the disassembly touches `this` only when `ci` is null); if not, the receipt says `ui_changed` "no Ability button found";
- that `CheckPrimes` enters the custom mode with no Tower selected;
- that `customInput` is null after `ExitCustomMode`, so the base `OnValidPositionCursorUp` is not run after a successful click;
- that `GetCustomInputData()` has no side effects outside the targeting mode;
- which Tower a click at `at` selects: FakeWorld believes the nearest within 8 board units (the run clicks just off the Druid once the cooldown is over);
- that `TapTowerAbilityBehavior.selectedTower` names the Tower Overclock went on (the receipt's `TowerId`; without it the result has no `onTower`);
- which Towers are valid targets: FakeWorld believes every Tower in the Match, the owner included, except Paragons and the Ability's banned Tower Types;
- that `BloodSacrificeInput`, `TechBotInput` and `TechBotUnlinkInput` take a Tower on `CursorUp` like `OverclockInput` (mapped `tower` from their class names only);
- that a press while the Ability `IsActive` does nothing (the lens then reads it not ready);
- that closing a **Targeting Mode** the game opened itself (after AmbushTech's press) frees the next prime;
- that a paused Match (a popup or the Level-up Overlay) holds back the queued `ApplyCustomInputData`: the settle does not count those frames;
- that a missed click leaves the mode open (`invalid_target`) and `CancelPrime` releases the input (a `place_tower` right after works);
- whether the Druid shows the Overclock buff on screen.

A run with any step skipped exits 1 and has not passed. If the Overclock step fails, degrade `prim.PrimeAbility.tower` with the observed reason before release. Position Ability Targets (Darkshift, Mega Mine, Spirit Walk) use the same mechanism and stay degraded (`prim.PrimeAbility.position`) until one runs live; tower-then-position and multi-point ones (`RedeployInput`, `AmbushTechInput`, Carpet Bomb) are `other` and not mapped.
