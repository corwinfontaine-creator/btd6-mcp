# 09 - Ability Targets, part 2: how the game commits each remaining Ability Target (58.2, static read)

Research date: 2026-12-20. Target: BTD6 58.2 (the build research 07 ran on), generated interop at `<game>/MelonLoader/Il2CppAssemblies/Assembly-CSharp.dll`.

This note follows research 07's "Ability Targets" section. That section proved Overclock (a **Tower** target, committed by one `CursorUp`) live. Here I read how the game commits every other **Ability Target** input class. I also answer whether Overclock may target its own Engineer. Nothing here ran live. Research 07 wins wherever the two disagree.

## Method and confidence

- **The printer.** I rebuilt the signature printer from `prototype/http-spike:prototypes/PROTOTYPE-signature-dump/Program.cs` plus its csproj, in a temp folder outside the repo. I extended it the way research 07's pass did:
  - `derived:`, `find:`, `calls:` and `xref:` modes;
  - fields in declaration order (`ORDER=1`), which give the field offsets used below;
  - `dis:`, which disassembles `GameAssembly.dll` at a method's native address with MelonLoader's own `Iced.dll`. It names call targets through `MethodAddressToToken.db` and decodes string literals from `global-metadata.dat`.
- **What stays out of the repo.** Its output stays out of the repo, and so does any disassembly (ADR 0006). This note describes behaviour in prose and names types and members. It quotes no code.
- **Confidence levels:**
  - **High**: a signature, or a call or string literal read directly from the disassembly.
  - **Medium**: a branch or field reading that depends on a field offset or a virtual-slot mapping.
  - **Low**: inferred from names, or from the fact that players can use the Ability at all.
- **Virtual slots on `CustomInput`.** They come from `InputManager.Update`, `CursorDown` and `CursorUp`, matched against which subclasses override what: `0x1C8 Update`, `0x1D8 CursorDown`, `0x1E8 CursorUp`, `0x218 IsPositionValid`, `0x228 OnValidPositionCursorUp`, `0x238 OnInvalidPositionCursorUp` (Medium-High).
- **Folded methods.** Several base `CustomInput` virtuals have "no native address" (identical-code folding): `CursorDown`, `CursorUp`, `IsPositionValid`, `OnValid…` and `OnInvalid…`. Their bodies cannot be read. Where this note relies on what they do, it says so.
- **`InputManager` field offsets** (declaration order, Medium):

  | Offset | Field |
  |---|---|
  | `+0xD8` | `customInput` |
  | `+0xF1` | `inPowerMode` |
  | `+0xF3` | `inCustomMode` |
  | `+0xF8` | `placementModel` |
  | `+0x100` | `placementEntityId` |
  | `+0x120` | `PlacementModeSuccessCallback` |
  | `+0x128` | `inPlacementMode` |
  | `+0x129` | `cursorInWorld` |
  | `+0x130` | `cursorPositionWorld` |
  | `+0x138` | `cursorPositionWorldLast` |
  | `+0x140` | `entityPositionWorld` |
  | `+0x148` | `lastValidPosition` (`Nullable<Vector2>`) |
  | `+0x158` | `placementRestrictions` |
  | `+0x160` | `cursorMode` |

  `get_CursorWorldPosition` returns `+0x130`, which confirms that one.

## 1. Answers in brief

1. **Position Ability Targets come in two families. Today's `CommitAbility` drives only one of them.**
   - **Click family:** `SelectPointInput` and `AmbushTechInput`. These commit inside `CursorUp`, `IsPositionValid` and `OnValidPositionCursorUp`. `CommitAbility` already runs those calls.
   - **Placement family:** `RepositionTowerInput` (Darkshift), `DeployInput` (`Deploy`, `PlaceProjectileAt`) and `SubTowerDeployInput`. These open the game's **tower placement mode** (`InputManager.EnterPlacementMode(model, TowerPlacementSuccess, forTowerId, …)`) and commit only through `InputManager.TryPlace()`. `TryPlace` then calls the input's `TowerPlacementSuccess(pos)`, which runs `AbilityToSimulation.ApplyCustomInputData` and `ExitCustomMode`.
   - `CommitAbility` never calls `TryPlace`. With today's code a Darkshift click would most likely end `invalid_target`, with the **Targeting Mode** left open. **High** for the call chain, **Medium** for the predicted outcome.
2. **`TryPlace` places at `entityPositionWorld` (`+0x140`), not at `cursorPositionWorld`.**
   - `InputManager.Update` copies the cursor into `entityPositionWorld` every frame (follow mode), and `TryPlace` reads that field.
   - With one player setting on, `TryPlace` also snaps to `lastValidPosition` (`+0x148`), which `Update` fills from the real pointer.
   - A commit that sets only `cursorPositionWorld` and calls `TryPlace` in the same frame therefore places where the real mouse was. **Medium-High.**
3. **Cancelling a placement-family mode needs `ExitPlacementMode`.** `ExitCustomMode` does not leave placement mode. `CancelAllPlacementActions` calls both. **High.**
4. **Redeploy (`RedeployInput`) is a three-step gesture:**
   1. `CursorDown` on a valid **Tower**;
   2. the pointer moves at least `distToInitiatePlacement` away, which opens placement mode in `Update`;
   3. `TryPlace` at the drop point.

   It commits `{objectIdValue = that Tower, vector2Value = drop point}`. **High** for the calls, **Medium** for the distance gate.
5. **Door Gunner (`DoorGunnerInput`) commits on one `CursorDown`**, on a **Tower** in `DoorGunnerCIData.validTowerIds`. No `CursorUp` is involved. **High.**
6. **Ambush Tech (`AmbushTechInput`) commits on one `CursorUp`** at any in-world point, with no validation, through `UnityToSimulation.ApplyAbilityCustomInputData`. The mode is opened by the sim, not by the Ability's button. **High.**
7. **Carpet Bomb is not a press-time Ability Target.**
   - `CarpetBombAbility.GetCustomInputClass(true)` returns **null**. The button and the mod both pass `true`, so the press fires it at once.
   - Its points are set beforehand through the Ace Paragon's **Targeting** button. That button opens `ParagonCarpetBombSelectMultiPoint` through the tower-and-TargetType `Init`, which commits with `ApplyTargetTypeData` plus `SetAbilityCustomInputData` (it sets the points and does not fire).
   - `SelectMultiPointInput` has no Ability path at all. **High.**
8. **Overclock does not exclude its owner** (outside Paragon mode).
   - `TapTowerAbilityBehavior.GetCustomInputData` lists every non-banned Tower.
   - `TapTowerAbilityBehavior.IsBanned` never reads the owner.
   - `OverclockInput.CursorUp` and `Overclock.Activate` make no owner check either.
   - Only in Paragon mode (`OverclockModel.isParagonMode`) does `Overclock.IsBanned` ban the owner, and any Paragon of the owner's base type.
   - So the game would accept Overclock on the Engineer itself. **High** for the absence of a check; the in-game effect is unverified.

## 2. The shared machinery (what "one click" is)

`InputManager.Update` does the following each frame (High for the calls, Medium for the order):
1. It reads the pointer.
2. It calls `CursorDown()` or `CursorUp()` on a button edge.
3. It calls `CheckPrimes()`, which enters custom mode for a primed input.
4. When `inPlacementMode`, it updates `entityPositionWorld`: copied from `cursorPositionWorld` when `cursorMode == 0` (follow), or nudged by `(cursor − cursorLast) × 0.33` and clamped to `Constants.worldXMin`/`worldXMax`/`worldZMin`/`worldZMax` in nudge mode.
5. When `inCustomMode`, it calls `customInput.Update(unityWorldPos, cursorPositionWorld, cursorActive)` (slot `0x1C8`). In placement mode it also asks `customInput.IsPositionValid(entityPositionWorld, …)` to colour the ghost.

`InputManager.CursorDown()` calls `customInput.CursorDown(cursorPositionWorld, cursorInWorld)` (slot `0x1D8`) in custom mode. **High.**

`InputManager.CursorUp()` runs four steps in custom mode, in order. **High** for the shape, **Medium** for the slots.
1. It calls `customInput.CursorUp(pos, inWorld)`.
2. If `customInput` is still set, it checks `IsPositionValid(pos, inWorld)`:
   - when true, it calls `OnValidPositionCursorUp(pos, inWorld)` and goes on;
   - when false, it calls `OnInvalidPositionCursorUp(pos, inWorld)` and **returns**.
3. If any mode is still open (`InAnyMode()`), it runs the mode branches. The power branch runs only when `inPowerMode && !inPlacementMode`, through `CheckPowerLocation` and `CheckAndConsumePower`/`ActivatePower` at `cursorPositionWorld`. Then the Geraldo and Corvus branches.
4. Finally, in placement mode, it calls `TryPlace()`. Drop-and-lock and nudge settings change when this happens: on a nudge-mode first touch it sets `cursorMode = 2` instead.

**Base `IsPositionValid` must return true.** `RepositionTowerInput`, `RedeployInput` and `SubTowerDeployInput` do not override it. If the folded base returned false, step 2 would return before `TryPlace`, and players could never Darkshift or Redeploy. **Low-Medium**: inferred, because the body is folded.

`InputManager.TryPlace()` (High for the calls, Medium for the fields):
- It returns at once unless `inPlacementMode`.
- `canPlace = bridge.CanPlaceTowerAt(entityPositionWorld, placementModel, inputId, placementEntityId)`. The tower being moved is passed as `forTowerId`, so its own footprint does not block.
- If `lastValidPosition` has a value that differs from `entityPositionWorld`, it sets `entityPositionWorld = lastValidPosition` and plays "TowerSnapSounds". `Update` fills `lastValidPosition` only when a Profile setting (`Btd6Player` data `+0x528`, byte `+0x39`) is on, and clears it when the pointer drifts past a distance.
- It runs every `PlacementRestriction.CanPlace(entityPositionWorld, placementModel)` in `placementRestrictions`. Any false means no placement.
- On success, it invokes `PlacementModeSuccessCallback(entityPositionWorld)`, then calls `ExitPlacementMode()`, unless the game is in multi-placement or `cursorMode` is 2 or 3.
- A refusal leaves both modes open.

`InputManager.ExitCustomMode()` calls `customInput.ExitInputMode()`, clears `customInput` and clears `inCustomMode`. It does **not** call `ExitPlacementMode`. `CancelAllPlacementActions()` calls `ExitTowerMode`, `ExitPowerMode`, `ExitInstaMode`, `ExitPlacementMode`, `ExitCustomMode` and others. **High.**

## 3. Per input class

The **Ability** behaviour behind each class comes from its `GetCustomInputClass` string literal (High). Which Tower or Hero carries that behaviour is game data, so it can only be read live.

| Input class | Sim behaviour(s) | Cursor events that commit it | Commit call and data | Mode family |
|---|---|---|---|---|
| `OverclockInput` | `TapTowerAbilityBehavior` (`Overclock`, `TakeAim`) | 1 × `CursorUp` on a Tower | `AbilityToSimulation.ApplyCustomInputData {objectIdValue}` | click (live) |
| `BloodSacrificeInput`, `TechBotInput`, `TechBotUnlinkInput` | `BloodSacrifice`, `TechBotLink`, `TechBotUnlink` | 1 × `CursorUp` on a Tower | same, after `GetSelection` and `List.Contains` (one list for Blood Sacrifice; three checks for Tech Bot) | click |
| `SelectPointInput` | `ComortaratedStrike` (through `TargetSelectedPointModel.GetTargetTypeCustomInputClass` → "SelectPointInput") | 1 × `CursorUp` at a point | `OnValidPositionCursorUp` → `AbilityToSimulation.ApplyCustomInputData` | click |
| `AmbushTechInput` | `AmbushTech` | 1 × `CursorUp` in world | `UnityToSimulation.ApplyAbilityCustomInputData {vector2Value}` | click, sim-primed |
| `RepositionTowerInput` | `Darkshift` | placement: 1 × `TryPlace` | `TowerPlacementSuccess` → `ApplyCustomInputData {vector2Value}` | placement |
| `DeployInput` | `Deploy`, `PlaceProjectileAt` | placement: 1 × `TryPlace` (after `IsPositionValid` on `CursorUp`) | `TowerPlacementSuccess` → `ApplyCustomInputData {objectIdValue = data.towerId, vector2Value}` | placement |
| `SubTowerDeployInput` | `ActivateAttackCreateTowerPlacement` | placement: 1 × `TryPlace` | `TowerPlacementSuccess` → `ApplyCustomInputData {vector2Value}` | placement |
| `RedeployInput` | `Redeploy` | `CursorDown` on a Tower, a pointer move ≥ `distToInitiatePlacement`, then `TryPlace` | `TowerPlacementSuccess` → `ApplyCustomInputData {objectIdValue = picked Tower, vector2Value}` | press, then placement |
| `DoorGunnerInput` | `DoorGunner` | 1 × `CursorDown` on a Tower | `CheckForSelectedTower` → `ApplyCustomInputData {objectIdValue, vector2Value = click}` | press |
| `ParagonCarpetBombSelectMultiPoint` (a `SelectMultiPointInput`) | `CarpetBombAbility`, only for `GetCustomInputClass(false)` | `numberOfPoints` × `CursorUp`, opened from **Targeting** | `ApplyTargetTypeData(points[])` + `SetAbilityCustomInputData {vector2ValueArr}` (sets the points, no fire) | Targeting, not Ability |
| `SelectMultiPointInput` | none for Abilities (its Ability `Init` has no body of its own) | – | `ApplyTargetTypeData(points[])` | Targeting only |
| `BeastHandlerMergeInput` | none (tower-behaviour `Init` only) | – | `TowerToSimulation.ApplyCustomInputData` | not an Ability |

### 3.1 `RepositionTowerInput` (Darkshift)

**Members.**
- `Init(im, ability)`, `EnterInputMode`, `ExitInputMode`, `Update(Vector3, Vector2, bool)`, `TowerPlacementSuccess(Vector2)` and `GetHelperMessage`.
- Fields:

  | Offset | Field |
  |---|---|
  | `+0x30` | `ability` |
  | `+0x38` | `data` (`RepositionTowerCIData`) |
  | `+0x40` | `targetImage` |
  | `+0x48` | `enterPlacement` |
  | `+0x49` | `instaExit` |

  The offsets come from their uses (Medium).
- It has no `CursorUp`, `CursorDown` or `IsPositionValid` of its own (High).

**Data.**
- `Darkshift.GetCustomInputData` builds `RepositionTowerCIData`: `helperMsg` (from the model), `towerId` (the Darkshift Tower's own id), `placementZoneAssetId` and `placementZoneAssetScale`, and `restrictPlacementRadius`.
- `restrictPlacementRadius` is the Tower's range (read from a behaviour found with `GetBehaviorInDependants`) when `DarkshiftModel.restrictToTowerRadius` is set, and 0 otherwise. **Medium** for which field holds which value.

**Flow.** High for the calls, Medium for the flags.
1. `EnterInputMode` does four things:
   - it looks up the Tower (`bridge.GetTower(data.towerId)`) and puts the zone image at its position;
   - if `restrictPlacementRadius > 0`, it adds a `RadiusPlacementRestriction(GetSimPosition(), radius)` through `InputManager.AddNewPlacementRestriction`;
   - it sets `enterPlacement`;
   - if the Tower is missing, it sets `instaExit` instead.
2. The next `Update` runs one of three branches:
   - if `instaExit`, it calls `ExitCustomMode`;
   - if the sim Tower has either of two flags set (`+0xBC` or `+0x197`, unidentified), it calls `ExitPlacementMode` and returns;
   - otherwise, on `enterPlacement`, it clears the flag, takes some mutators off the Tower, calls `EnterPlacementMode(towerModel, TowerPlacementSuccess, towerId, …)` and puts the mutators back.

   Because `InputManager.Update` enters custom mode before it calls `customInput.Update`, the game is in placement mode by the end of the frame that opened the **Targeting Mode**.
3. Then a click: `CursorUp` runs the base custom calls, then `TryPlace`. `TryPlace` checks `CanPlaceTowerAt` for the Tower's own model at the new spot (`forTowerId` = itself) and the radius restriction. It then calls `TowerPlacementSuccess(pos)`, which runs `ability.ApplyCustomInputData(inputId, {vector2Value = pos})` (`objectIdValue` stays zero) and `ExitCustomMode()`.

**What is checked:** the Tower model's placement rules at the target (land, water, overlaps; this Tower excluded) and, if the model says so, a radius around the Tower. The sim checks again at the end: `Darkshift.EndDarkshift` calls `Map.CanPlace(teleportPos, model, forExistingTower: this Tower, …)`.
- If that holds, it calls `Tower.PositionTower(teleportPos)` and `Tower.OnPlace`.
- If not, it calls `Ability.RefreshCooldown()` and the Tower stays where it was. What `RefreshCooldown` does to the cooldown was not decoded.

**Cancel.** Leave both modes: `CancelAllPlacementActions()`, or `ExitPlacementMode()` plus `ExitCustomMode()`. `RepositionTowerInput.ExitInputMode` only destroys its image.

**Read-back:**
- `Darkshift.Activate` calls `StartDarkshift(rData.vector2Value)`.
- `Darkshift` holds `rData` (`CustomInputData`), `teleportPos` (the target), `shifting` (true while the shift runs) and `frameToMove`.
- After `towerSpawnDelayFrames` the Tower's position (`TowerToSimulation` position, or `Tower.Position`) is the target.
- `Ability.createdBehaviors` holds the `Darkshift` behaviour, the same way it holds `Overclock` (research 07).

### 3.2 `DeployInput` (`Deploy`, `PlaceProjectileAt`)

**Members.**
- `Init(im, ability)` and the tower `Init`, `EnterInputMode` (folded), `Update`, `IsPositionValid`, `IsSimTowerValid(Tower, Vector2)`, `TowerPlacementSuccess`, `GetId` (returns "DeployInput") and `GetHelperMessage`.
- Fields: `ability` and `data` (`DeployCIData`: `helperMsg`, `towerId`, `towerModelToDeploy`, `withinRange`, `withinBaseTowerId`, `withinBaseTowerTier`, `withinBaseTowerPath`, `withinCircleIntersectRange`, `towerPos`, `useBeastHandlerContribution`), plus `enterPlacement` (`+0x40`).

**Data, per behaviour.**
- `PlaceProjectileAt.GetCustomInputData` sets `helperMsg` = "MortarMessage" and `towerModelToDeploy` = a `TowerModel` taken from its model through a virtual call. That is most likely `PlaceProjectileAtModel.mockTowerModel` (Medium).
- `Deploy.GetCustomInputData` uses "Heli Pilot Redeploy Message" and also consults `DoorGunner`.

**Flow.** High.
1. `Update`, on `enterPlacement`: it clears the flag and calls `EnterPlacementMode(data.towerModelToDeploy, TowerPlacementSuccess, data.towerId or the Tower's own id, ignoreNudgeOnFirstTouch: true, 0)`.
2. The click: on `CursorUp`, `DeployInput.IsPositionValid` must pass, because it is the custom-mode step 2 above. It checks:
   - the distance from the Tower's sim position (`withinRange`);
   - `withinBaseTowerId`, `withinBaseTowerPath`, `withinBaseTowerTier` and `withinCircleIntersectRange`, which require a point near a Tower of a given base, path and tier (`TowerManager.GetTowers`, `IsSimTowerValid`).

   Then `TryPlace` checks `CanPlaceTowerAt` for `towerModelToDeploy`. For `PlaceProjectileAt` that is the mock tower, so its area types decide land or water.
3. Commit: `TowerPlacementSuccess(pos)` calls `ability.ApplyCustomInputData({objectIdValue, vector2Value = pos})` and `ExitCustomMode()`. With a tower-behaviour `Init` it calls `TowerToSimulation.ApplyCustomInputData` instead.

**Read-back:**
- `PlaceProjectileAt.ApplyCustomInputData` stores `rData`, then a Vector3 of the point with `Map.GetTerrainHeight` (High).
- `PlaceProjectileAt` has `rData`, `hasSelectedPosition`, `emitProjectileAt` and `projectiles`.
- `Deploy` has `rData`, `isDeployingTower` and `placeholderTower`.

### 3.3 `SubTowerDeployInput` (`ActivateAttackCreateTowerPlacement`)

- `EnterInputMode` enters placement mode directly with its `TowerModel data` (the sub-tower) and the `TowerPlacementSuccess` callback.
- `CursorDown` is overridden; its body is folded (likely empty).
- Commit is `TryPlace`, then `ApplyCustomInputData {vector2Value = pos}` and `ExitCustomMode`.
- `ActivateAttackCreateTowerPlacement.CanUseAbility` checks `Simulation.AreRoundsActive()`.
- **High** for the calls. Read-back: a new sub-tower at the point (diff the Tower list).

### 3.4 `SelectPointInput` (Ability path; `ComortaratedStrike`)

**Members.**
- Both `Init`s, `EnterInputMode`, `ExitInputMode`, `Update`, `IsPositionValid`, `IsSimTowerValid`, `OnValidPositionCursorUp`, `OnInvalidPositionCursorUp` and `GetHelperMessage`.
- Fields: `ability`, `cii` (`SelectTargetCIData`: `numberOfPoints`, `pathSegmentRange`, `withinRange`, `withinBaseTower*`, `useBeastHandlerContribution`, images, `clearOnInit`, `hidePrevious`, `fromTowerBehavior`), `type` and the images.

**Validation (`IsPositionValid`):**
- the distance to the Tower (`withinRange`);
- `UnityToSimulation.IsPathSegmentIsInRange(x, y, pathSegmentRange)`, which requires the point to be near the track;
- the `withinBaseTower*` rule through `TowerManager.GetTowers` and `IsSimTowerValid`.

A failure goes to `OnInvalidPositionCursorUp`, which shows "InvalidTarget". **High.**

**Commit** (`OnValidPositionCursorUp`, one click). One of three branches runs: `TowerToSimulation.ApplyCustomInputData` (tower behaviour), `UnityToSimulation.ApplyTargetTypeData(…, Vector2)` (**Targeting**), or `AbilityToSimulation.ApplyCustomInputData` (**Ability**). Then it calls `ExitCustomMode`. **High.**

**Read-back:** `ComortaratedStrike.selectedPoint`. `ComortaratedStrike.Activate` calls `ComortaratedStrikeSimBehavior.OnActivate(model, owner, position)`. Note that `ComortaratedStrike.ApplyCustomInputData` is a 16-byte stub whose body I did not read.

### 3.5 `AmbushTechInput` (`AmbushTech`)

**Members:** `Init(im, ability)`, which reads `AmbushTechCIData`: `abilityId`, `helperMessage` "TechBotSetAmbushInstruction", `numberOfPoints` and `targetImageId`. Also `EnterInputMode`, `ExitInputMode`, `Update` (moves the marker), `CursorUp` and `GetId` (returns "AmbushTechInput").

**How the mode opens.** High for the calls, Medium for the trigger.
- `AmbushTech.GetCustomInputClass` returns "AmbushTechInput" only while a flag at `AmbushTech+0x70` (unidentified) is set; the bool argument is ignored. So the Ability button normally fires it untargeted.
- The mode is opened by `AmbushTech.PerformCustomUIAction(actionId)`. That calls its own `GetCustomInputClass(true)`, then `Simulation.PrimeCustomAbilityInput(ability, class)`, which reaches the UI at `TowerSelectionMenu.OnPrimeCustomAbilityInput`. That method calls `CancelClicked`, then `GetCustomInputAbility(…, true)`, then `CanUseAbility`, then primes the input.
- `PerformCustomUIAction` is reachable from `UnityToSimulation.PerformCustomUIAction(inputId, towerId, uiActionId)`, a selection-menu custom button. That fits research 07's note that a press opens a **Targeting Mode** no Plan owns.

**Commit.** One `CursorUp`. If `isCursorInWorld` is set, it calls `bridge.ApplyAbilityCustomInputData(inputId, ability tower id, data.abilityId, {vector2Value = pos})`, then `ExitCustomMode`. It makes no range or area check. `numberOfPoints` is read but not used in `CursorUp`. **High.**

**Read-back:**
- `AmbushTech.ApplyCustomInputData` stores `data.vector2Value` at `+0x98` (High).
- `Activate` then calls `CreateZone(Vector3(point, terrainHeight))` and `StartDraw()`.
- Read `AmbushTech.targetZone` / `TargetZone` (an `Entity`) for the zone's position.

### 3.6 `RedeployInput` (`Redeploy`)

**Members.**
- `Init`, `EnterInputMode`, `ExitInputMode`, `Update`, `CursorDown`, `CheckForSelectedTower(Vector2)` (no caller found), `CleanUpImages`, `TowerPlacementSuccess` and `GetHelperMessage`.
- Fields:

  | Offset | Field |
  |---|---|
  | `+0x30` | `ability` |
  | `+0x38` | `data` (`RedeployCIData`: `validTowerIds`, `helperMsg`, `helperMsgBanned`, `validTargetImgId`) |
  | `+0x48` | `selectedTower` |
  | `+0x50` | `distToInitiatePlacement` |
  | `+0x54` | `enterPlacmentMode` |
  | `+0x58` | `cursorDownLoc` |
  |  | `targetImages` |

  Medium.

**Flow.** High for the calls, Medium for the gates.
1. `CursorDown(pos)`, while no Tower is picked:
   - `GetSelection(pos, 20)`;
   - it must be a `TowerToSimulation` whose byte `+0x30` is clear;
   - its `Id` must be in `validTowerIds`. Otherwise it calls `SetHelperMessage(helperMsgBanned)`.

   On success: `CleanUpImages`, `selectedTower = it`, `cursorDownLoc = pos`, `enterPlacmentMode = true`.
2. `Update`, once `enterPlacmentMode` is set and the `cursorPosWorld` argument is at least `distToInitiatePlacement` from `cursorDownLoc`: it clears the flag, juggles mutators as Darkshift does, and calls `EnterPlacementMode(selected Tower's model, TowerPlacementSuccess, selected id, …)`.
3. `TryPlace` (placement checks for the picked Tower's model, the picked Tower excluded), then `TowerPlacementSuccess(pos)`, which calls `ApplyCustomInputData({objectIdValue = selectedTower.Id, vector2Value = pos})` and `ExitCustomMode`.

**Valid Towers:** `Redeploy.GetCustomInputData` lists every Tower that `Redeploy.IsBanned` does not ban. `IsBanned` uses `Tower.owner`, `IsSelectable`, "Marine", "Sauda", `IsBeastHandlerPet`, `upgradeBanList` and `towerBanList`.

**Read-back:**
- `Redeploy.Activate` calls `GetTowerById(rData.objectIdValue)`, then `StartRedeploy(rData.vector2Value)`.
- `Redeploy` holds `targetTower`, `isRedeployingTower`, `isMovingToTower`, `placeholderTower` and `rData`.
- Afterwards the target Tower's position is the drop point.

### 3.7 `DoorGunnerInput` (`DoorGunner`)

**Flow.**
- `CursorDown(pos, inWorld)`, when in world, calls `CheckForSelectedTower(pos)`, which runs `GetSelection`, then the `TowerToSimulation` class check, then `validTowerIds.Contains`. On a miss it shows the helper message through the `InputManager` delegate at `+0x1C0`.
- On a hit it calls `CleanUpImages`, then `ability.ApplyCustomInputData({objectIdValue = Tower.Id, vector2Value = pos})`, then exits.
- `DoorGunnerInput` has no `CursorUp`. **High.** Research 07 said so statically; this confirms the commit.

**Valid Towers:** `DoorGunner.IsBanned` uses `owner`, `IsHero`, `IsSelectable`, `isGeraldoItem`, `IsBeastHandlerPet`, "BeastHandler", "Sheriff", "Marine" and a ban list.

**Read-back:** `DoorGunner.Activate` calls `GetTowerById`, then `StartMovingToTower`. Read `DoorGunner.targetTower`, `hasPickedUpTower` and `isMovingToTower`.

### 3.8 Carpet Bomb (`CarpetBombAbility`, `ParagonCarpetBombSelectMultiPoint`)

**`CarpetBombAbility.GetCustomInputClass(bool)`** returns "ParagonCarpetBombSelectMultiPoint" only when the bool is **false**, and null for `true`. This is a `cmovne` on the argument (High). The game's Ability button and hotkey both pass `true` (research 07). So pressing Carpet Bomb fires it at once, with no **Ability Target**. Its points default to `DefaultTargetPositions`, or to whatever was set before.

**Where the points come from.** `ParagonCarpetBombSelectMultiPoint.Init` (the tower and TargetType overload) does three things:
- it reads `UnityToSimulation.GetTargetTypeCustomInputData(towerId, TargetType)`;
- it finds the `CarpetBombAbilityModel` (`GetDescendant`);
- it reads the Ability's `GetCustomInputData()` (`SelectTargetCIData` "TT_SetTarget").

So it is opened from the Ace Paragon's **Targeting** control, not from the Ability. Its `Init(im, ability)` just forwards to the tower overload.

**Commit.** One `CursorUp` per point:
- `selectPoints` grows (`pointIndex++`) until it reaches `cii.numberOfPoints`;
- the second point must satisfy `minLengthReached` (`CarpetBombAbilityModel.minPathDistance`);
- then it calls `UnityToSimulation.ApplyTargetTypeData(inputId, towerId, type, points[])` and `UnityToSimulation.SetAbilityCustomInputData(inputId, towerId, abilityId, {vector2ValueArr = points})`, and `ExitCustomMode`.

`SetAbilityCustomInputData` stores the points and does not activate (research 07). **High** for the calls, **Medium** for the point rule.

**Read-back:** `CarpetBombAbility.TargetLocations` and `rData.vector2ValueArr`.

### 3.9 Re-check of the Tower inputs

`BloodSacrificeInput.CursorUp`, `TechBotInput.CursorUp` and `TechBotUnlinkInput.CursorUp` have the same shape as `OverclockInput.CursorUp`:
1. `GetSelection`;
2. the class check;
3. `List.Contains` (three checks for Tech Bot), with `SetHelperMessage` and return on a miss;
4. `ApplyCustomInputData`;
5. `ExitCustomMode`.

This confirms statically that the mod's `tower` mapping (`TowerLens.AbilityTargetOf`) is right for them. **High.** It is still not run live.

## 4. Overclock and its own Engineer

| Place | What it does about the owner | Source |
|---|---|---|
| `TapTowerAbilityBehavior.GetCustomInputData` | For each Tower from the sim factory (`FactoryFactory.GetUncast<Tower>`): skip it if `this.IsBanned(tower)` (virtual), skip duplicates, otherwise add `tower.Id` to `validTowerIds`. **No owner comparison.** | disassembly, High |
| `TapTowerAbilityBehavior.IsBanned(tower)` | Reads only the target. It bans a model flag at `+0x134`, `IsBeastHandlerPet`, any model with a particular child model, `!IsSelectable`, Tower byte `+0xBC`, `isPowerTower`, a "BeastHandler" with no active pets except a "Gyrfalcon", and names in a static ban list. **It never reads `this`, so the owner is not excluded.** | disassembly, High |
| `Overclock.IsBanned(tower)` | If `overclockModel.isParagonMode`: bans `tower == own Tower`, a Paragon of the same `baseId`, pets, `!IsSelectable`, and the same Beast Handler and ban-list rules. Otherwise it calls the base `IsBanned`. | disassembly, High |
| `OverclockInput.CursorUp` | `GetSelection`, then `validTowerIds.Contains`, then the `IsParagon && !isParagonMode` refusal, then commit. No owner check. | disassembly, High |
| `Overclock.Activate` | `selectedTower = GetTowerById(selectedTowerId)`. Its duration comes from the target's tier, clamped to `tierBasedDurationMultiplier`, and Heroes use the last entry. Then the mutator (`AddParagonMutator` for a Paragon target in Paragon mode). No owner check. | disassembly, High |
| `OverclockModel`, `OverclockCIData` | No `canTargetSelf` or exclusion-set field. `OverclockModel` holds `lifespanFrames`, `rateModifier`, `villageRangeModifier`, `mutatorId`, `maxStacks`, `tierBasedDurationMultiplier`, `paragonDurationMultiplier`, `isParagonMode`, `paragonZoneRange` and others. `OverclockCIData` holds `validTowerIds`, `isParagonMode` and messages. | signatures, High |

**Conclusion.** Outside Paragon mode, the game builds the owner into the valid list. The UI accepts a click on it, and the sim applies the Overclock mutator to it. The live list in research 07 included #393, the Engineer itself, which agrees. Whether the buff has a visible effect on the Engineer, and whether a later patch blocks it in the sim, can only be seen live. The mod's `ValidTargetsOf` (`TowerLens.cs`) is right to keep the owner.

## 5. Against the current code (no edits made)

1. **`TowerLens.AbilityTargetOf`.**
   - It maps `RepositionTowerInput`, `DeployInput`, `SubTowerDeployInput` and `SelectPointInput` to `position`. Only `SelectPointInput` commits through the calls `CommitAbility` runs.
   - `AmbushTechInput` also commits that way, through one in-world `CursorUp`. But it is primed by the sim, not by the button (§3.5), and the mod maps it to `other`.
2. **`AbilityTargetPrimitives.CommitAbility`, for the placement family.** After the custom-mode half (which it already runs), the commit should do what `InputManager.CursorUp` does next:
   1. if `IsPositionValid` refused, stop: the Ability Target is invalid and the mode stays open;
   2. if `im.inPlacementMode`, set `im.entityPositionWorld` (and `cursorPositionWorld`) to the target;
   3. clear or match `lastValidPosition`, so the snap in `TryPlace` cannot move the point;
   4. call `im.TryPlace()`;
   5. accept once `inCustomMode` is false.

   All of these are the game's own UI calls, and none is on the banned list. The commit should also wait for `inPlacementMode` before it is called. The prime's settle currently waits for `inCustomMode` only; for this family it should wait for `inCustomMode && inPlacementMode`.
3. **`PrimePrimitives.CancelPrime`.**
   - It calls `ExitCustomMode()` and then calls `CancelAllPlacementActions()` only if `InAnyPrime(im) || im.customInput != null`.
   - `InAnyPrime` does not include `inPlacementMode`, and `ExitCustomMode` clears `customInput`. So a cancelled Darkshift, Deploy or Redeploy would leave the game in placement mode, with the ability's `TowerPlacementSuccess` still wired as `PlacementModeSuccessCallback`.
   - Add `inPlacementMode` to that condition, or call `ExitPlacementMode` too.
4. **Redeploy.** One job can make the press, the move and the release with the game's own methods, without the real pointer:
   1. `ci.CursorDown(towerPos, true)`;
   2. `ci.Update(unityPos, dropPos, true)`, which passes the distance gate and enters placement mode;
   3. the placement commit above at `dropPos`.

   A new `onTower` + `at` pair would carry it. That is a new Primitive or Commit shape, so it needs a protocol bump (`protocol/README.md`).
5. **Door Gunner.** `ci.CursorDown(towerPos, true)` alone commits it. That is a **Tower** target with a different event; a separate commit branch would be needed.
6. **Carpet Bomb.**
   - With `GetCustomInputClass(true)` it already reads as `none`, so `use_ability` should fire it like any untargeted Ability, at its current or default points.
   - The ParagonCarpetBombSelectMultiPoint name in `AbilityTargets.OtherUnmapped` (`TowerViews.cs`) cannot appear from the lens today.
   - Choosing its points is a **Targeting** feature (TargetType custom input), not an **Ability Target**.
7. **`SelectMultiPointInput`** is Targeting-only, so it can come off the Ability list.
8. **Aside: Powers.** `PrimePrimitives.Commit` sets `cursorPositionWorld` and calls `TryPlace()` for Powers, Instas and shop items.
   - `TryPlace` returns at once unless `inPlacementMode`.
   - The power branch of `CursorUp` runs only when `inPowerMode && !inPlacementMode`, and calls `CheckAndConsumePower` and `ActivatePower` at `cursorPositionWorld`.
   - So a non-placement Power, if any is primed that way, may not be committed by `TryPlace`, and a placement one would use `entityPositionWorld`.
   - **Medium.** It is outside this note's scope and still unverified live (research 07 lists Powers as degraded).

## 6. Which named Ability uses which class

- **Darkshift → `RepositionTowerInput`.** `Darkshift.GetCustomInputClass` returns "RepositionTowerInput". **High.**
- **Mega Mine → unknown statically.**
  - No type is named for it.
  - Admiral Brickell's mine placement fits `PlaceProjectileAt` (`DeployInput`, with a mock-tower placement check that can require water), but that is **Low**.
- **Spirit Walk (Corvus) → unknown statically.** No Ability behaviour names it. Corvus's spirit uses the `SpiritTowerMovement` tower behaviour (`TargetingState`), which may not be an Ability Target at all. **Low.**

The game data holds the answer. A live read of `GetCustomInputClass(true)` on each Ability, which `get_tower` already reports as `inputMode`, settles both. Run it on a Brickell of level 10 or higher and on a Corvus with Spirit Walk.

## 7. Live checks this note asks for

1. **Darkshift:**
   - the prime settles with `inPlacementMode` true;
   - the placement commit (`entityPositionWorld` + `TryPlace`) moves the Tower after `towerSpawnDelayFrames`, and `Darkshift.teleportPos` equals the target;
   - a spot outside the radius, or on the track, keeps both modes open;
   - the cancel leaves neither mode open.
2. **The base `CustomInput.IsPositionValid`** lets `CursorUp` reach `TryPlace` for `RepositionTowerInput`.
3. **The `lastValidPosition` snap:** with the Profile's placement-snap setting on, a commit with the real pointer elsewhere still lands on the target once `lastValidPosition` is cleared first.
4. **Mega Mine and Spirit Walk:** what `inputMode` reports for each.
5. **Overclock on its own Engineer:** the Engineer is `mutatedWith` "Overclock" and its attack rate changes.
6. **Carpet Bomb:** `use_ability` fires it as an untargeted Ability.
7. **Redeploy and Door Gunner**, if they get mapped: the event sequences in §5.4 and §5.5.

## Sources

All sources are in `Assembly-CSharp` of the 58.2 interop, read through the signature printer and the disassembler described above. The member names are cited in place.
- `Il2CppAssets.Scripts.Unity.UI_New.InGame.*` input classes: `InputManager` (`Update`, `CursorDown`, `CursorUp`, `TryPlace`, `ExitCustomMode`, `CancelAllPlacementActions`, `get_CursorWorldPosition`, `get_isNudgeModeDisabled`, `get_isDropAndLock`), `RadiusPlacementRestriction` and `PlacementRestriction.CanPlace`.
- `Il2CppAssets.Scripts.Simulation.Towers.Behaviors.Abilities.Behaviors.*` behaviours: `GetCustomInputClass`, `GetCustomInputData`, `ApplyCustomInputData`, `Activate`, `IsBanned`, and `Darkshift.EndDarkshift`/`StartDarkshift`.
- `Il2CppAssets.Scripts.Models.Towers.*CIData` and `...Abilities.Behaviors.*Model` signatures.
- `TargetSelectedPointModel.GetTargetTypeCustomInputClass` and `TowerSelectionMenu.OnPrimeCustomAbilityInput`.
- Xrefs from `MethodXrefScanCache.db`: who calls `GetCustomInputAbility`, `AbilityToSimulation.GetCustomInputData`, `SetAbilityCustomInputData`, `ApplyAbilityCustomInputData` and `Simulation.PrimeCustomAbilityInput`.
- The float constants in `TryPlace`/`Update` (1e-10 snap epsilon, nudge scale 0.33, selection radius 20), read from `GameAssembly.dll`.
