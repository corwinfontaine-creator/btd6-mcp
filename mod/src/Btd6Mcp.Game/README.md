# Btd6Mcp.Game

The only project that touches IL2CPP (design §1.1). It builds to one file, `Btd6Mcp.dll`, which also contains Core's source (see the csproj comment). It cannot be unit-tested: it needs the running game. It is checked by:

1. compiling against the generated interop in `<game>/MelonLoader/Il2CppAssemblies` (and, in CI, against `doombubbles/btd6-ci-dependencies` stubs);
2. `sh mod/tools/check-banned-calls.sh`, which fails on any call from research README §5;
3. `hello.capabilities`, filled by Probe at startup and at each Match start;
4. live conformance (`npm run conformance -- --live`), run by hand.

## Files

| File | What it is |
|---|---|
| `ModEntry.cs` | `BloonsTD6Mod` composition root. `OnApplicationStart` builds `MelonFrameHost` and `GameWorld` and starts Core through `CoreRuntime.Start` with the connection directory `<game>/UserData/btd6-mcp` and `hello`'s versions (`Application.version`, Mod Helper's assembly version, `worksOn` 58.2, a fresh session id). `OnUpdate` advances the frame counter and calls `Tick(4 ms)`. Mod Helper hooks append Journal events. `OnApplicationQuit` stops Core. |
| `CoreRuntime.cs` | `IJournalSink` and the wiring: Core's `ModCore` over the raw `GameWorld` (its Dispatcher wraps it in `GatedWorld`), `MelonFrameHost`, the Journal, and the Endpoint. Events are appended in FakeWorld's data shapes (`{tower, type}`, `{tower, tiers}`, `{layers}`, ...). |
| `MelonFrameHost.cs` | `IFrameHost` via `MelonCoroutines.Start`; `FrameYield.EndOfFrame` becomes `WaitForEndOfFrame`. `Frame` and `Now` are safe to read from any thread. |
| `World/GameWorld.cs` | `IGameWorld`: routes lenses and primitives, refuses degraded capabilities, holds receipts, re-probes per Match. |
| `World/GameAccess.cs` | Guarded singletons: bridge, Profile (null until loaded), `CanGetFlagged` (fails closed), `IsAccountFlagged` (null until loaded), Tower lookup by Tower Id, the simulation's 2D position. |
| `World/ReceiptBook.cs` | Receipts: opened pending by `Actuate`, settled by the game's `Action<bool>` callback, a coroutine, or a settle check run on later `Observe` calls. |
| `World/Probe.cs` | `Need` (a type and member checked by reflection, with arity) and `ProbeRunner`. |
| `Lenses/*.cs`, `Primitives/*.cs` | One family per file, each a part of `GameWorld` with its own `...Needs()` list for Probe. |

## Lenses

Rounds are 0-based in the game and 1-based in every DTO (research 07). A Tower's World Position is `tower.Position.X/Y` from the simulation, never Unity's `position.y` (the trap in research 07).

| Lens | File | Game members |
|---|---|---|
| `screen` | `ScreenLens.cs` | `Game.instance`, `MenuManager.instance` / `IsTransitioning` / `GetCurrentMenuName`, `UI.instance.isLoadingGame`, `InGame.instance` / `bridge` / `matchStarted` / `matchWon` / `waitingForVictoryScreen` / `MatchLost` / `SelectedMap` / `SelectedDifficulty` / `SelectedMode`, `bridge.AreRoundsActive`, `InGameData.CurrentGame.selected*` and `dcModel.name` (`ModeFacts.eventName`), the localised Map id (`ModeFacts.mapName`), `PopupScreen.instance.AllActivePopups`, `Popup.title` / `body`, child `TMP_Text` and `Button`, Mod Helper `CanGetFlagged` and `IsAccountFlagged` (guarded) |
| `match` | `BoardLens.cs` | `InGame.bridge`; Match id is a counter bumped on each Match start and restart |
| `board` | `BoardLens.cs` | `bridge.GetCash`, `GetHealth`, `GetCurrentRound`, `GetEndRound`, `GetAllTowers`, `GetInputId`; `TowerToSimulation.Def` (`baseId`, `tiers`, `upgrades`, `isSubTower`), `tower.Position`, `sellFor`, `TargetType.id`, `GetUpgradeCost(path, tier, -1, false)`, `Abilities` (`IsReady`, `CanUseAbility`, `IsPassive`), `IsParagon`, `GetParagonDegreeMutator().degree`, `hero`; `GameModel.GetUpgrade(id).path`; `TimeManager.FastForwardActive`; `ProfileModel.inGameSettings.autoPlay` |
| `tower(id)` | `TowerLens.cs` | the above plus `bridge.IsUpgradeLocked`, `TowerToSimulation.IsUpgradeBlocked`, `IsNotUpgradeable`, `IsTargetTypeSwitchingLocked`, `CanUpgradeToParagon`, `GetTargetTypeCustomInputClass`, `Def.targetTypes`, `Def.paragonUpgrade`, `bridge.GetUpgradeCost(id, 0, 6, -1, true)`, `AbilityToSimulation.CooldownRemaining` / `model.displayName` / `GetCustomInputClass(false)` |
| `tower_types` | `TowerTypesLens.cs` | `GameModel.towerSet`, `heroSet`, `GetTowerFromId`, `bridge.GetTowerCost(model, inputId)`, `Btd6Player.HasUnlockedTower` / `HasUnlockedHero` |
| `names(kind)` | `TowerTypesLens.cs` | Core's kinds (`NameKinds`): `tower_type` `towerSet`, `hero` `heroSet`, `power` `powers`, `monkey_knowledge` `allKnowledge`, `upgrade` `upgrades`, `map` `GameData.Instance.mapSet.StandardMaps`, `difficulty` `DifficultyType.allDifficulties`, `mode` `ModeType.allModes`, `save` `ProfileModel.savedMaps` (id = Map, display = "round N"); `insta_pack` is empty for now; display names from `LocalizationManager.textTable` |
| `placement(type, pos)` | `PlacementLens.cs` | `bridge.CanPlaceTowerAt(pos, model, inputId, ObjectId.Invalid)`, `GetTowerCost`, `GetCash` |
| `map` | `MapLens.cs` | `bridge.Model.map`: `areas[].polygon.points`, `type`, `isBlocker`, `isDisabled`; `paths[].points[].point`, `isHidden`; `mapName` |
| `hero` | `HeroLens.cs` | `TowerToSimulation.hero` (`level`, `maxLevel`, `costToLevelUp`); Corvus: `Simulation.GetCorvusManagerExists` / `GetCorvusManager`, `CorvusManager.LookupSpellByType`, `bridge.GetCorvusSpellStatus`; Geraldo: `bridge.GetGeraldoShopInventory`, `StockItems` (`name`, `remaining`), `GetModifiedCost`; theme buttons: `bridge.UpdateTsmThemeInfo` |
| `inventory` | `ProfileLens.cs` | `ProfileModel.powersData[id].Quantity`, `instaTowers[type][].tiers` / `Quantity` (read only) |
| `profile` | `ProfileLens.cs` | `ProfileModel.monkeyMoney.Value`, `KnowledgePoints`, `xp.Value`, `acquiredKnowledge`, `unlockedTowers`, `unlockedHeroes`; `IsAccountFlagged` (read only) |
| `ui(path?)` | `UiLens.cs` | `Object.FindObjectsOfType<Button>()`, `IsInteractable`, child `TMP_Text`; paths are `/Root/Child/...` as `GameObject.Find` takes |

Hero Panel control ids: `level_up`, `spell:<CorvusSpellType>`, `shop:<Geraldo item name>`, `ui:<theme button id>`.

## Primitives

| Primitive | File | Game members (all Player Path) | Settles on |
|---|---|---|---|
| `Place` | `PlacePrimitives.cs` | `CanPlaceTowerAt`, `GetTowerCost`, `GetCash`, then `bridge.CreateTowerAt(inputId, pos, model, ObjectId.Invalid, isInstaTower: false, callback, ignoreInventoryChecks: false, ignorePlacementChecks: false, isEditorTower: false, costOverride: -1, deductCash: true, frontierId: -1)` | the callback, then a Tower Id diff |
| `Upgrade` | `TowerPrimitives.cs` | `UpgradeTower(inputId, id, path, nonUpgradeCashInvestment: 0, callback)` after the `tower` lens checks | the callback |
| `UpgradeParagon` | `TowerPrimitives.cs` | `UpgradeTowerParagon(inputId, id, nonUpgradeCashInvestment: 0, callback)` | the callback |
| `Sell` | `TowerPrimitives.cs` | `SellTower(inputId, id)` | the Tower is gone after the action queue drains |
| `SetTargeting` | `TowerPrimitives.cs` | `SetNextTowerTargetType(inputId, id, false)` repeated to reach the option, in `Def.targetTypes` order | the Tower reports that Targeting |
| `SetTargetPoint` | `TowerPrimitives.cs` | `ApplyTargetTypeData(inputId, id, tower.TargetType, pos)` | the queue drains |
| `ActivateAbility` | `TowerPrimitives.cs` | `ActivateAbility(inputId, ability.Id)`, for an Ability with no Ability Target only | the Ability is no longer ready |
| `PrimeAbility` | `AbilityTargetPrimitives.cs` | `AbilityButton.CheckAndActivateAbility(alty, im)` (any `AbilityButton` found by `Resources.FindObjectsOfTypeAll`), which runs the game's own checks and `PrimeCustomInput`; refused first when the capability for the Ability's input class (`AbilityInputs.CapabilityOf`) is degraded | `inCustomMode` (and `inPlacementMode` for the Placement Ghost); refused at once when `customInput` stayed null |
| `PanelControl` | `HeroPanelPrimitives.cs` | `PurchaseHeroLevelUp(inputId, id, callback)`; `ActivateCorvusSpell(inputId, spell.corvusSpellModel)`; `PerformTsmThemeAction(inputId, id, button, info)` (Geraldo items go through `Prime`/`Commit`, ADR 0004) | callback / drain / drain |
| `Prime` | `PrimePrimitives.cs` | `InputManager.PrimePower(PowerButton, PowerModel)`, `PrimeInsta(StandardInstaTowerButton, TowerModel)`, `PrimeTowerShopItem(TowerBasedShopMenuItemUi, model)`, with the game's own button found by `Resources.FindObjectsOfTypeAll`. A Power is refused first when the capability of its input class (`PowerInputs`, `prim.PrimePower.<class>`) is degraded, or when `PowerModel.tower` disagrees with the class | the input mode is entered (for a placed Power, placement mode too). A Power the game stored but did not enter power mode for (the real pointer off the map, research 10 §2.1) is cleared with `ExitPowerMode` and refused `ui_changed` |
| `Commit` | `PrimePrimitives.cs`, `AbilityTargetPrimitives.cs` | Insta Monkey and shop item: `InputManager.cursorPositionWorld = pos`, then `TryPlace()`. Power, by its input class (research 10): instant and track are `cursorPositionWorld = pos`, `cursorInWorld = true`, then the game's own `InputManager.CursorUp()` (twice when `ignoreFirstUp` was set: the game swallows the release of the button press), whose power branch checks, consumes and activates it; placement is the Placement Ghost (`entityPositionWorld = pos`, `lastValidPosition` cleared, `TryPlace()`, shared with the Ability ghost). Ability prime, by its input class: a click is `cursorPositionWorld = pos` (the target Tower's position for `onTower`), `customInput.CursorUp(pos, true)`, then the game's own follow-up (`IsPositionValid` ? `OnValidPositionCursorUp` : `OnInvalidPositionCursorUp`) while `customInput` is set; a press is `customInput.CursorDown(towerPos, true)`; the Placement Ghost is the click, then `entityPositionWorld = pos`, `lastValidPosition` cleared, `TryPlace()`; Redeploy is `CursorDown` on the Tower, `customInput.Update(.., dropPos, true)`, then the Placement Ghost at `dropPos`. Read back from `Ability.createdBehaviors`: `selectedTower`, `DoorGunner`/`Redeploy.targetTower`, `Darkshift.teleportPos`, `rData.vector2Value` | the mode closed and the owned count went down by one. Power: refused at once when the game kept its mode open; accepted when the Match's own count of the Power (`Simulation.GetPowerInventory(input).GetPowerInventoryCount`/`Remaining`) or the Profile's changed, or, for a placed Power, when a new Tower appeared (read back with its position). Ability prime: refused `invalid_target` at once when the mode stayed open; accepted once the Ability is no longer ready |
| `CancelPrime` | `PrimePrimitives.cs` | `ExitPowerMode` (also when only `powerModel` is stored) / `ExitInstaMode` / `ExitGeraldoItemMode` / `ExitCustomMode`, else `CancelAllPlacementActions` | at once |
| `StartRound` | `RoundPrimitives.cs` | `bridge.StartRound()` | `AreRoundsActive` |
| `SetFastForward` | `RoundPrimitives.cs` | `TimeManager.FastForwardActive = on` | at once |
| `SetAutoStart` | `RoundPrimitives.cs` | `bridge.SetAutoPlay(on)` | the queue drains |
| `OpenMenu` | `MenuPrimitives.cs` | `MenuManager.OpenMenu(name, null, false, true)`, only for a name of `UiPaths.OpenableScreens` that equals the game's own `SceneNames` constant; every other Screen's `prim.OpenMenu.<screen>` is degraded | `GetCurrentMenuName() == name` |
| `CloseMenus` | `MenuPrimitives.cs` | a menu stuck opening is `ForceCloseMenu(name, true)`-ed, then `MenuManager.CloseAllMenus()` (unverified-live) | `GetCurrentMenuName() == "MainMenuUi"` and not transitioning |
| `PressButton` | `MenuPrimitives.cs` | `GameObject.Find(path).GetComponent<Button>().onClick.Invoke()`; `popup:<label>` presses that button of the top popup; `hero:<towerId>` presses that **Hero Tile**, found in `HeroUpgradeDetails.heroButtons` by `HeroButton.HeroId` (its own `Button.onClick`, else `HeroButton.OnClick()`), refused as `locked` when `Btd6Player.HasUnlockedHero` says no; `title:start` runs `TitleScreen.OnPlayButtonClicked()` | at once |
| `LoadMatch` | `MenuPrimitives.cs` | `HideAllPopups`, `CloseAllMenus`, wait until not transitioning, 1 s, `InGameData.CreateNewInstance`, `Editable.SetupNormalGame(map, null)`, `selectedMap` / `selectedDifficulty` / `selectedMode`, `UI.instance.LoadGame(null, null, null, true, false)` | `LoadGame` was called |
| `ContinueSave` | `MenuPrimitives.cs` | `ProfileModel.GetSavedMap(map, out save)`, then the same sequence with `LoadGame(null, null, save, true, false)` | `LoadGame` was called |
| `Restart` | `MenuPrimitives.cs` | `InGame.instance.RunRestart()` | at once |
| `QuitToMenu` | `MenuPrimitives.cs` | `InGame.instance.ReturnToMainMenu().StartCoroutine()` | at once |
| `Capture` | `CapturePrimitive.cs` | at `WaitForEndOfFrame`: `ScreenCapture.CaptureScreenshotAsTexture()`, `ImageConversion.EncodeToJPG(tex, 85)`, `InGame.GetWorldFromPointer` on a grid between 10 % and 90 % of the screen | the receipt carries `CaptureView`; sample pixels are Unity screen points (origin bottom-left) scaled to the image, and Core's AffineFit flips them to the image's top-left origin |

Popups are never pressed implicitly: `LoadMatch` and `ContinueSave` refuse while a popup is open, and only `PressButton("popup:<label>")` or a popup button's path presses one. That includes the "Modded Client" popup, which Core's `press_popup` sends only with `userDecision: true` (an Account Decision the user made).

Purchases (Monkey Knowledge, Heroes, upgrades, Power and Insta Monkey packs, the defeat-screen continue, Freeplay) have no primitive of their own: Core's Plans press the game's own buttons with `PressButton` at UiPaths. Those paths are not pinned yet, so Probe reports `prim.PressButton.shop_<kind>`, `prim.PressButton.hero_skin` and `prim.PressButton.defeat_continue` degraded and their Plans answer `unsupported` (research 07, "Menu names"). The hero select Screen's paths and labels were read live: its tiles are pressed through `hero:<towerId>` (the `PressButton` row above); pressing a tile that way is unverified-live. Nothing here calls a method that takes a price or writes the Profile.

## Journal events (ModEntry)

| Mod Helper hook | Event |
|---|---|
| `OnMatchStart` | `MatchStarted` (also re-probes and starts a new Match id) |
| `OnRestart` | `MatchRestarted` (same) |
| `OnMatchEnd` (`InGame.Quit`) | `MatchQuit` |
| `OnRoundStart` | `RoundStarted(GetCurrentRound() + 1)` |
| `OnRoundEnd` | `RoundEnded(n)`, n being the Round last started |
| `OnVictory`, `OnDefeat` | `Victory`, `Defeat` |
| `PostBloonLeaked(bloon)` | `Leaked(bloon.bloonModel.layerNumber)` |
| `OnTowerPlaced`, `OnTowerSold(tower, amount)` | `TowerPlaced(id, baseId)`, `TowerSold(id, amount)` |
| `OnTowerUpgraded` | `TowerUpgraded(id, tiers)`, or `HeroLevelled(id, tier)` for a Hero |
| `OnAbilityCast(ability)` | `AbilityCast(towerId, abilityModel.name)` |

## Capabilities that start degraded

Each mapped input class has its own capability, `prim.PrimeAbility.<InputClass>` (`AbilityInputs.CapabilityOf`), because classes that share a gesture still have their own checks and read-back. A class built but not run live stays degraded while `AbilityInputs.Unproven` (Core, keyed by class) lists it; delete exactly the classes research 07 records a live pass for. The commit each gesture makes is in research 09 §3 and `AbilityTargetPrimitives.cs`:

- a **click** (`SelectPointInput`; `BloodSacrificeInput`, `TechBotInput`, `TechBotUnlinkInput` on a Tower): the input's `CursorUp`, then `IsPositionValid` and `OnValidPositionCursorUp`.
- the **Placement Ghost** (`RepositionTowerInput` for Darkshift, `DeployInput` for Deploy and `PlaceProjectileAt`, `SubTowerDeployInput`): the prime waits for `inPlacementMode`, then the commit runs the input's `CursorUp`/`IsPositionValid`, sets `entityPositionWorld`, clears `lastValidPosition` and calls `TryPlace`. It is accepted once custom mode closes; a placement mode `TryPlace` left open (multi-placement, `cursorMode` 2 or 3) is then closed with `ExitPlacementMode`. Darkshift is reported at its point only once its Tower stands there (`EndDarkshift` may still refuse it); otherwise the result says `readBack: false`.
- a **press** (`DoorGunnerInput`): `CursorDown` on the Tower.
- **press-then-place** (`RedeployInput`): `CursorDown` on the Tower, the input's `Update` at the drop point, then the Placement Ghost commit.
- `prim.PrimeAbility.other`: always degraded. `AmbushTechInput` (opened by the Tech Bot's tower-menu button, not the Ability), `SelectMultiPointInput` and `ParagonCarpetBombSelectMultiPoint` (Targeting, not an Ability Target; Carpet Bomb's own press reads as untargeted and fires) and unknown classes. `use_ability` names the class and why. `ActivateAbility` refuses any Ability whose `GetCustomInputClass(true)` is set, or could not be read.

The tower lens reads `validTargets` (`GetCustomInputData()`) only for a class whose capability is ok, so a switched-off Ability is never read outside its mode.

For a live run, create `<game>/UserData/btd6-mcp/try-unproven` before starting the game: the unproven classes are then not degraded (still only through the game's own input classes), `hello.tryUnproven` is true and get_status says so, and `pnpm conformance:live targets` exercises Darkshift, Redeploy and Door Gunner. Remove the file afterwards. `RepositionTowerInput` (Darkshift) and `RedeployInput` (Redeploy) passed that walkthrough on 58.2 (research 07, "Ability Targets 2 live run") and are no longer switched off; Door Gunner was not reached.

Powers have one capability per input class too, `prim.PrimePower.instant`, `.track` and `.placement` (`PowerInputs`, research 10), plus `prim.PrimePower.other` (always degraded) for Powers the mod has not mapped. All three passed `pnpm conformance:live powers` on 58.2 (research 07, "Powers live run") and are no longer switched off, so `PowerInputs.Unproven` is empty. A newly mapped class starts there, the same `try-unproven` file switches it on for a live run, and its entry is deleted once research 07 records its live pass. Run the powers walkthrough again after every game update.

`prim.PrimeAbility.OverclockInput` does not start degraded: it is ok when its members resolve. `pnpm conformance:live abilities` passed with nothing skipped on 58.2 (research 07); run it again after every game update. `CancelPrime` also closes a Placement Ghost (`CancelAllPlacementActions` when `inPlacementMode`), which `ExitCustomMode` leaves open (research 09 §2).

## Not yet verified (for live conformance)

From research §4, plus what this implementation assumed:

- **Q5** `UI.LoadGame` bools 4-5 and `SetupNormalGame`'s second argument were proven for a new game only. `ContinueSave` passing the save to `LoadGame` is unverified. `RunRestart` vs `Restart`: `RunRestart` is used.
- **Q6** Sell value is read from `TowerToSimulation.sellFor`; check it equals the refund `OnTowerSold` reports.
- **Q7** Profile fields (`powersData[...].Quantity`, `instaTowers`, `xp`) compiled against the interop but were not read live.
- **Q8** Every Mod Helper hook target still fires in v58.2. Round numbering at `OnRoundStart` (`GetCurrentRound() + 1`) is assumed.
- **Q11** Which singletons are null during loading: the `screen` lens reports `loading` whenever `InGame.bridge` is null or `UI.isLoadingGame` is set.
- **Q12** Whether `CreateTowerAt` with checks on can call back `false` for an occupied spot that `CanPlaceTowerAt` allowed (the receipt then says `other`).
- **Powers** (research 10, a static read of 58.2): that `CursorUp()` with `cursorInWorld` set reaches its power branch whatever the real pointer does (its early guard also calls `CancelAllPlacementActions` when some unnamed flags are set and `InGame.HitScene` misses); that `ignoreFirstUp` is the flag `PrimePower` sets; that `GetPowerInventoryCount` or `Remaining` changes on a use, in Sandbox too; whether Sandbox spends the Profile's Powers (research 10 H3); and whether Monkey Boost, Cash Drop and Dart Time are refused between Rounds (H5).
- **Q13** Whether Prime + `cursorPositionWorld` + `TryPlace()` commits at exactly that World Position, and consumes exactly one item. `CreatePlacementTower(pos)` is the alternative. The prime buttons are found with `Resources.FindObjectsOfTypeAll`; the Powers or Insta menu may need opening first (the receipt says `ui_changed`). Matching a Geraldo `TowerBasedShopMenuItemUi` by GameObject name is a guess.
- **Ability Targets** (research 07, "Ability Targets"): passed live with Overclock (58.2): the press with no Tower selected, the click on a Tower and at a spot just off it, a missed click and its cancel. After the click the receipt's `TowerId` is the Tower the sim holds as the target: `TapTowerAbilityBehavior.selectedTower` of the Ability's own behaviour, found in `Ability.createdBehaviors` (not `Simulation.factory`: behaviour types have no factory of their own, `RootObjectTypeInfoNoFactory` in a static read, so `Get<TapTowerAbilityBehavior>()` returned empty, and asking it for a behaviour type preceded two game crashes), for `onTower` and `at` alike; the Plan reports only that, never the Tower asked for. When the read fails, `onTower` is absent from the result. Still assumed: that `BloodSacrificeInput`, `TechBotInput` and `TechBotUnlinkInput` select on `CursorUp` as `OverclockInput` does (only `OverclockInput.CursorUp` was decoded); that `IsActive` is what keeps the button from pressing while an Ability runs; that a **Targeting Mode** the game opened itself (`AmbushTech.PerformCustomUIAction`) is safe to close with `ExitCustomMode` before the next prime; and that frames while a popup or the Level-up Overlay shows do not run the queued `ApplyCustomInputData`. Built from a static read only (research 09), degraded until `conformance:live targets` passes: the placement-ghost commit (that the base `IsPositionValid` lets `CursorUp` reach `TryPlace`, that setting `entityPositionWorld` and clearing `lastValidPosition` places at the target whatever the real pointer does, that `TryPlace` refusing leaves both modes open), Door Gunner's `CursorDown`, Redeploy's `Update` passing `distToInitiatePlacement` (the Unity world point passed to it is a guess), the read-backs, reading `DoorGunnerCIData`/`RedeployCIData` outside the mode, and what `inputMode` Mega Mine and Spirit Walk report.
- **Q15** `GetWorldFromPointer` affine fit on every map; the sample pixel scaling assumes `Screen.width/height` against the texture size.
- **Q16** Mode ids. Only `CanGetFlagged()` gates (ADR 0005); it is read on menu Screens too, and fails closed (true) if it throws.
- **Q18-21** UiPaths for buy buttons, the victory and defeat buttons, hero select; whether `PerformTsmThemeAction` with `UpdateTsmThemeInfo`'s entries drives Rosalia modes and stance toggles.
- Menu names other than `MainMenuUi` map to Screen ids by the words they contain (`ScreenOfMenu`).
- `GetUpgradeCost(path, tier, -1, false)`: the meaning of `tier` (taken as the Tier being bought) and of `overrideBaseCost = -1` (taken as "none"). The Paragon price uses `GetUpgradeCost(id, 0, 6, -1, true)`, also a guess.
- `SetNextTowerTargetType` cycles in `Def.targetTypes` order.
- `ApplyTargetTypeData` with the current `TargetType` sets a Mortar or Dartling target point.
- `board.autoStart` reads `ProfileModel.inGameSettings.autoPlay`; whether `SetAutoPlay` updates it.
- The title screen is reported when `MenuManager.instance` is null and `Game.instance` is not.
- `ModeFacts.eventName` from `InGameData.CurrentGame.dcModel.name`: right for races and challenges? Boss, CT and Odyssey names are not read. `mapName` is the localised Map id, null when the text table has no entry.
- `names(save)` from `ProfileModel.savedMaps` (key = Map id, `round + 1`); `names(upgrade)` from `GameModel.upgrades` names; `names(insta_pack)` has no source yet, so buying an Insta Monkey pack answers `unknown_name`.
- The bridge itself: HttpListener on 127.0.0.1:7643 from inside the game, connection.json in `UserData/btd6-mcp`, `hello` versions (`Application.version` format vs `worksOn` "58.2").
