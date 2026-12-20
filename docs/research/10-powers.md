# 10 - Powers: how the game commits each owned Power, and why `use_power` fails (58.2)

Research date: 2026-12-20. Target: BTD6 58.2, mod v0.1.5 as installed (protocol 1.9; `get_status` reports mod "0.1.0"), MelonLoader interop at `<game>/MelonLoader/Il2CppAssemblies/Assembly-CSharp.dll`.

This note is phases 1 to 3 of a diagnosis of `use_power` (feedback loop, reproduction, hypotheses). No product code was changed. Research 07 wins wherever the two disagree; this note extends research 09 §5 item 8, which flagged the problem at medium confidence.

## Method and confidence

- **Static reading.** The signature printer from `prototype/http-spike:prototypes/PROTOTYPE-signature-dump` with the `dis:`, `xref:` and `derived:` extensions research 09 describes, run outside the repo. Its output and any disassembly stay out of the repo (ADR 0006). This note names types and members and describes behaviour in prose.
- **Power data.** Which Power has a `tower` comes from a scratch copy of the Btd6ModHelper `btd6-game-data` export (v58.1, `Powers/*.json`), not from 58.2 itself. **Medium** for 58.2.
- **Live.** One Sandbox Match on Logs, Easy, through `pnpm conformance:live call`, on the installed v0.1.5 mod. Each owned Power was used once. Logs and screenshots stay in the session scratchpad (`powers-*`), not in the repo.
- **Confidence levels** are the ones research 09 uses: **High** for a signature, a call or a string literal read directly; **Medium** for a branch or field reading that depends on an offset or a virtual slot; **Low** for an inference from names.

## 1. Answers in brief

1. **`use_power` uses no Power today.** All seven owned Powers primed (the game entered power mode), then every commit was refused with `invalid_placement` ("The game refused to use X there."). Nothing appeared on the board, Cash did not change, no owned count changed, and `place_tower` worked after each call. **High** (live).
2. **The Powers come in two families, and `Commit` drives neither.**
   - **Power-mode family** (`PowerModel.tower` is null): Monkey Boost, Cash Drop, Dart Time (instant), and Road Spikes, Glue Trap, MOAB Mine (Track Powers, `Simulation.Powers.TrackPower`). The game commits these only in the power branch of `InputManager.CursorUp()`. `TryPlace()` returns at once for them, because they never open placement mode. **High.**
   - **Placement family** (`PowerModel.tower` set): Energising Totem. Priming opens the game's placement mode with the Power's `TowerModel`, and `TryPlace()` commits it at `entityPositionWorld`, not at `cursorPositionWorld`. **High** for the calls, **Medium** for the field reading.
3. **The commit needs the same fix Ability Targets 2 made for Darkshift and Redeploy**, in two forms: the placement family needs the ghost put at the target before `TryPlace` (`PlaceGhost` in `AbilityTargetPrimitives.cs`, minus its `customInput` steps); the power-mode family needs the `CursorUp` power branch, which nothing in the mod runs today.
4. **Sandbox accounting would hide a working commit.** The game takes the Power off the Profile in `PowersMenu.PowerUseSuccess`, which skips `Btd6Player.ConsumePower` when a menu flag is set (most likely `dontUsePlayerInventory`). The mod's `Commit` and `UsePowerRun` both demand that the Profile count drop by one. In a mode that does not spend the Profile, a Power that worked would still be reported refused. **Medium**; not yet seen live, because nothing committed.
5. **Priming depends on the real pointer.** `PrimePower` only records the button and the model; the game enters power mode later, in `CheckPrimes()`, and only while the real pointer is in the world and outside the Powers menu. **High** for the calls; untested live (the pointer sat over the map throughout).

## 2. How the game's own UI uses a Power

### 2.1 Prime

`InputManager.PrimePower(PowerButton pb, PowerModel pm)` (High, from its disassembly):
- calls `CancelAllPlacementActions()`;
- stores the button and the model in two fields (`+0xB8`, `+0xC0`; Medium) and sets a pending flag (`+0x12C`; Medium);
- does **not** enter power mode.

Its only caller in the cross-reference cache is `RoguePowerButton.PowerButtonDown(InputManager)`; `StandardPowerButton` overrides `PowerButtonDown` too, so the normal button most likely reaches it through that override (Medium: the cache folds identical bodies).

`InputManager.CheckPrimes()`, run from `Update`, does the rest (High for the calls, Medium for the fields):
- only when not yet in power mode, a model and a button are primed, `InGame.IsCursorInWorld(inputManager)` is true, and `BasePowersMenu.InsideMenuRect(GetCursorPosition())` is false;
- then it calls a virtual on the button, sets `inPowerMode` (`+0xF1`), calls `BasePowersMenu.StartPowerPlacement(button)`, `HidePlacementBlockingUI()` and `SetSelected(null)`;
- and, when the model's `tower` (`PowerModel +0x50`; Medium) is set, `EnterPlacementMode(tower, callback, …)`. The callback is the same delegate the Tower prime uses, which leads to `CreatePlacementTower`.

So whether a prime "takes" depends on where the real mouse is, on the frame after `PrimePower`. The mod's receipt waits for `inPowerMode` for 60 frames (`UntilPrimed`), so a pointer outside the world gives `ui_changed`, "the game did not enter its input mode".

### 2.2 Commit, power-mode family (no `tower`)

`InputManager.CursorUp()` has a power branch (High for the calls, Medium for the fields):
1. only when `inPowerMode` is set and `inPlacementMode` (`+0x128`) is not;
2. `UnityToSimulation.CheckPowerLocation(cursorPositionWorld, powerModel)` (`PowerManager.CheckLocation` → the Power's `Power.CheckLocation`; `TrackPower` overrides it). False ends the click with the mode still open;
3. `UnityToSimulation.CheckAndConsumePower(powerModel, inputId)` (`PowerManager.CheckAndConsumePower`: `Simulation.GetPowerInventory(input).HasInventory`, then `PowerInventory.CreatedPower`). False ends the click;
4. if the Power's name starts with "ITG_", `ActivateInstaTower`; otherwise `UnityToSimulation.ActivatePower(inputId, cursorPositionWorld, powerModel)`;
5. a virtual on `BasePowersMenu` with the primed button (slot `0x248`, most likely `PowerUseSuccess`; Medium);
6. `ExitPowerMode()`.

`TryPlace()` is never involved. It returns at once unless `inPlacementMode` (research 09 §2).

### 2.3 Commit, placement family (`tower` set)

- `CursorUp()` ends in `TryPlace()` in placement mode (research 09 §2).
- `TryPlace()` checks `CanPlaceTowerAt(entityPositionWorld, placementModel, …)` and the placement restrictions, may first snap `entityPositionWorld` to `lastValidPosition`, then invokes the callback and calls `ExitPowerMode()` among its exits (High).
- `CreatePlacementTower(Vector2)` **ignores its argument**: it reads `entityPositionWorld` (`+0x140`), moved to a fixed screen-centre point when the Power's model has a flag at `+0x7C` set (most likely `alwaysPlaceAtScreenCentre`; Medium), and calls `UnityToSimulation.CreateTowerAt(inputId, entityPositionWorld, placementModel, placementEntityId, isInstaTower = inInstaMode, callback, …, costOverride, …)` with the inventory and placement checks on. The callback reports success or failure to the Powers menu (slots `0x268`/`0x248`; Medium).
- `InputManager.Update` copies the real pointer into `entityPositionWorld` every frame (research 09 §2). A commit that sets only `cursorPositionWorld` places at the real mouse.

### 2.4 Who takes the Power off the Profile

- `Btd6Player.ConsumePower(powerId, qty)` has one caller: `PowersMenu.PowerUseSuccess(PowerButton)` (High).
- `PowerUseSuccess` jumps past `ConsumePower` when a `BasePowersMenu` byte at `+0x90` is set, and when a `PowersMenu` byte at `+0xE9` is set (High for the branches). By declaration order, `+0x90` is most likely `dontUsePlayerInventory` (`DontUsePlayerInventory`), and `+0xE9` one of `instasDisabled` or `rogueInventory` (Low-Medium: it depends on which earlier fields are static).
- The Match's own count is separate: `Simulation.GetPowerInventory(input)` (`PowerInventory.powerCounts`, `powerMaxes`, `GetPowerInventoryRemaining`).

## 3. Per owned Power

| Power (owned) | `tower` (game data) | Game's input path | Commit call that consumes it | Read-back |
|---|---|---|---|---|
| Monkey Boost ×3 | null; `MonkeyBoostModel`; not between Rounds | power mode, instant | `CursorUp` power branch → `ActivatePower` at the cursor (position unused) | Tower rate mutator (`MonkeyBoost.MonkeyBoostMutator`) |
| Cash Drop ×1 | null; `CashDropModel`; not between Rounds | power mode, instant | same | Cash (a crate to collect: unverified) |
| Dart Time ×2 | null; `DartTimeModel`; not between Rounds | power mode, instant | same | Tower and projectile speed |
| Road Spikes ×2 | null; `RoadSpikesModel` (`TrackPower`) | power mode, point on the Track | same, `TrackPower.CheckLocation` then `TrackPower.CreateProjectile` at the cursor | a projectile on the Track, not a Tower; `PowerManager.powerPlaceHistory` |
| Glue Trap ×2 | null; `GlueTrapModel` (`TrackPower`) | same | same | same |
| MOAB Mine ×2 | null; `MoabMineModel` (`TrackPower`) | same | same | same |
| Energising Totem ×3 | `TowerModel_EnergisingTotem` | power mode **and** placement mode, like a Tower | `TryPlace` at `entityPositionWorld` → `CreatePlacementTower` → `CreateTowerAt` | a new Tower (power tower) on the board |

The "not between Rounds" column is `canBeActivatedBetweenRounds = false` in the export (research 03 §3.1).

## 4. Against the current code (no edits made)

- **`MatchPlans.UsePowerRun`** primes, commits at `at ?? (0, 0)` ("the game's own input mode ignores it", which holds only for instant Powers), then demands `before - after == 1` on the Profile (`CheckConsumedOne`).
- **`GameWorld.PrimePower`** (`PrimePrimitives.cs`) finds a `PowerButton` with `Resources.FindObjectsOfTypeAll`, calls `InputManager.PrimePower`, and waits for `inPowerMode`. This worked live for all seven Powers.
- **`GameWorld.Commit`** sets `cursorPositionWorld`, calls `TryPlace()`, and is accepted only once no prime is open **and** the Profile count dropped; otherwise, after 60 frames, `invalid_placement` ("still primed") or `other` ("prime closed but nothing was consumed").
  - Power-mode family: `TryPlace()` returns at once, the mode stays open, so the result is always `invalid_placement`, whatever `at` is.
  - Placement family: `TryPlace()` tests the real mouse position, not `at`.
- **Reusable code from Ability Targets 2.** `AbilityTargetPrimitives.PlaceGhost` already does the placement-family commit (sets `cursorPositionWorld` and `entityPositionWorld`, clears `lastValidPosition`, calls `TryPlace`). Its first half drives `customInput`, which a Power does not have, so a Power needs the ghost half only. Nothing in the mod runs the `CursorUp` power branch.
- **FakeWorld** (`FakeWorld.cs`, `Commit` on a `PrimeKinds.Power` prime) decrements the Power on any commit, and `PurchaseTests.Use_power_primes_then_commits_and_consumes_exactly_one` passes. Per CLAUDE.md, that belief is what live disproved: the scenario comes first, then FakeWorld.
- **`get_status`** lists `prim.Prime.power` and `prim.Commit` as working (not degraded), so `use_power` is offered as working.
- **Wording.** A refused Power is narrated as "That Tower cannot stand at (x, y)…", the `invalid_placement` text for Towers; for an instant Power it even prints a position the caller never gave.

## 5. Live run (Logs, Easy, Sandbox, 58.2, v0.1.5)

**Setup.** `start_match {Logs, Easy, Sandbox, onSave: refuse}` started Match m-4 (no save existed on Logs). Its "Sandbox Mode" popup was dismissed with `dismiss_popup OK`; no Level Up or Monkey Knowledge page appeared. The Match counts Round 1 as running all Match long, so `start_round` answered `not_ready` (as its hint says for Sandbox). A Dart Monkey #206 at (0, 40) was placed first.

**The real pointer.** It rested at screen (3519, 539) in the game's window (2560..4480 × 0..1080), the game in the foreground, before every call. That is the window's centre, about World Position (18, -1): the Track's edge beside the pond, where `check_placement` says a Dart Monkey cannot stand (nearest valid spot (34, -1)).

**Owned counts.** The same before the Match, in it before the first use, after every use, and after leaving: Monkey Boost 3, Energising Totem 3, Cash Drop 1, Dart Time 2, MOAB Mine 2, Glue Trap 2, Road Spikes 2. No Power was consumed, so the "is Sandbox free" question stays open (§6, H3).

| Call | Tool returned | In the game |
|---|---|---|
| `use_power {MonkeyBoost}` | `rejected_by_game` / `invalid_placement`, "The game refused to use MonkeyBoost there." | no boost glow on #206; count 3 → 3 |
| `use_power {CashDrop}` | same | Cash 9,999,659 → 9,999,659; count 1 → 1 |
| `use_power {DartTime}` | same | nothing visible; count 2 → 2 |
| `use_power {RoadSpikes, at (-80, 0)}` (Track) | same, "That Tower cannot stand at (-80, 0)" | no spikes in the screenshot; count 2 → 2 |
| `use_power {GlueTrap, at (22, -40)}` (Track) | same | no glue; count 2 → 2 |
| `use_power {MoabMine, at (77, 0)}` (Track) | same | no mine; count 2 → 2 |
| `use_power {EnergisingTotem, at (130, 90)}` (land; `check_placement` says a Dart Monkey can stand there) | same | no totem; Tower list unchanged; count 3 → 3 |

- After the first refusal, `place_tower` placed Dart Monkey #229; after the last one, `place_tower` placed #252 at (130, 90), the spot the Totem was refused. So the runner's `CancelPrime` left no prime or placement mode open. **No hang, no crash**, nothing in the MelonLoader log beyond capability lines.
- Each refusal took the full commit wait (60 frames), consistent with "still primed".
- `quit_to_menu` left the game on the main menu.

## 6. Hypotheses, ranked

The feedback loop is one live call (about 10 s, deterministic so far, red today):

```
cd server && pnpm conformance:live call use_power '{"power":"RoadSpikes","at":{"x":-80,"y":0}}'
```

It is red on `ok: false` / `invalid_placement`, and green on `ok: true` with the spikes visible at `at`. Minimised: one Power, one call, in any Match; neither the Power nor `at` changes the outcome.

1. **H1 (power-mode family, six of seven owned Powers). `Commit` calls `TryPlace`, which does nothing outside placement mode; these Powers commit only in the `CursorUp` power branch.**
   - Predicts: today, any `at` gives the same refusal (seen); running the branch's checks and calls at `at` in one frame (`cursorPositionWorld = at`, `CheckPowerLocation`, `CheckAndConsumePower`, `ActivatePower`, the menu's success call, `ExitPowerMode`) makes Road Spikes appear at `at` and closes power mode.
   - Falsified if: spikes, glue or a mine appear after today's `use_power` when the real mouse rests over the Track and the game is in focus. (The mouse sat on the Track's edge in this run and nothing appeared, which already counts against any "real click commits it" alternative.)
2. **H2 (placement family: Energising Totem). `TryPlace` places at `entityPositionWorld`, which `Update` copies from the real pointer each frame; the mod sets only `cursorPositionWorld`.**
   - Predicts: with the real mouse over open land, today's `use_power {EnergisingTotem, at: A}` places a Totem **at the mouse**, not at A, and reports success; with the mouse on the Track (this run) it is refused for any A (seen). Setting `entityPositionWorld = A` and clearing `lastValidPosition` before `TryPlace` (the `PlaceGhost` half) places it at A.
   - Falsified if: a Totem appears at A while the mouse is elsewhere.
3. **H3 (accounting). Even with H1 and H2 fixed, a Sandbox use is reported refused: `PowerUseSuccess` skips `Btd6Player.ConsumePower` there (the `+0x90` flag), and `Commit` and `CheckConsumedOne` require the Profile count to drop.**
   - Predicts: in Sandbox the effect happens, the owned count stays, and the tool answers "prime closed but nothing was consumed" or "accepted … but consumed nothing"; in a Standard Match the count drops by exactly one and the tool succeeds.
   - Falsified if: the Profile count drops in Sandbox (then Sandbox spends the user's Powers, and live tests there must stop), or does not drop in Standard.
   - Read-back that holds in both: the Match's own `PowerInventory` (`GetPowerInventoryRemaining`) or the menu's success callback, rather than the Profile.
4. **H4 (prime). The prime takes only while the real pointer is in the world and outside the Powers menu (`CheckPrimes`).**
   - Predicts: with the mouse over the right-hand menu, outside the window, or (unverified) with the game out of focus, `use_power` answers `ui_changed`, "the game did not enter its input mode", before any commit.
   - Falsified if: `inPowerMode` is set with the mouse outside the window.
   - Not tested: the mouse was not moved, as it is the user's.
5. **H5 (between Rounds). Monkey Boost, Cash Drop and Dart Time cannot be used between Rounds (`canBeActivatedBetweenRounds = false`); once H1 is fixed, a Standard Match between Rounds would still refuse them, probably at `CheckPowerLocation`.**
   - Predicts: refusal between Rounds, success during one. Sandbox cannot show it (its Round always runs).
   - Lower rank: it does not explain today's failure, which happens during a Round too.

## 7. Live checks still owed

- H2's first prediction (the Totem following the mouse), H4, and whether Sandbox spends Powers (H3) all need the commit fixed first, or a pointer the user moves.
- Read-back for each Power once a commit works: the Totem in the Tower list; Track Powers through `PowerManager.powerPlaceHistory` or the projectile list; Cash for Cash Drop; a rate change for Monkey Boost.

## 8. What the fix built

On `fix/powers`, protocol 1.10. **Since run live:** `pnpm conformance:live powers` passed 40 checks, 0 failed, 0 skipped on 58.2, and every owned Power committed (research 07, "Powers live run", which wins over this section). H1 (instant, track), H2 (placement) and H3 (Sandbox leaves the Profile) held; H4 was not tested with the pointer off the map.

- **One capability per input class.** `PowerInputs` (Core) maps each Power to `instant`, `track` or `placement` (§3), each its own `prim.PrimePower.<class>`. All three stay degraded (`PowerInputs.Unproven`) until a live run proves them; `prim.PrimePower.other` (unmapped Powers) is always degraded. GameWorld refuses a prime whose `PowerModel.tower` disagrees with the class.
- **H1, instant and track.** The commit is the game's own `InputManager.CursorUp()`, with `cursorPositionWorld` at the target and `cursorInWorld` set. `PrimePower` sets `ignoreFirstUp` (the `+0x12C` byte of §2.1 by a reading of `CursorUp`'s first guard, Medium), which makes the first `CursorUp` in a mode the swallowed release of the button press, so the click is a second call. Nothing calls `ActivatePower`, `CheckAndConsumePower` or `powerManager` (banned). Risk: `CursorUp`'s guard also calls `CancelAllPlacementActions` when unnamed flags (`+0x68`/`+0x6A`/`+0x6B`) are set and `InGame.HitScene` misses.
- **H2, placement.** `PlaceGhostAt` (the ghost half of PR #7's `PlaceGhost`, now shared): `entityPositionWorld` at the target, `lastValidPosition` cleared, `TryPlace()`.
- **H3, accounting.** Acceptance no longer needs the Profile to drop: GameWorld accepts on the Match's own `PowerInventory.GetPowerInventoryCount`/`Remaining`, the Profile's count, or (placement) a new Tower; `use_power` reports `consumed: 0` or `1`. FakeWorld believes Sandbox leaves the Profile as it was.
- **H4, priming.** A prime that does not take within 60 frames is cleared with `ExitPowerMode` (which clears `powerButton` and `powerModel`, High) and refused `ui_changed`, naming the pointer; `CancelPrime` clears a stored Power too.
- **H5** is not modelled: an instant Power refused between Rounds answers `rejected_by_game`/`other` with the mode closed.

### 8.1 After review (run live with the rest, research 07)

- **Prime wait.** `use_power` waits on the Power prime past `PowerInputs.PrimeFrames` (60), so a prime that does not take answers `ui_changed`, not `wait_timeout`. GameWorld's pending check acts only on the prime it was opened for, so a stale one cannot clear a later prime.
- **Refusal causes.** A Power refused with the mode kept open and the Match's own `GetPowerInventoryRemaining` at none is `other`, not "not on the Track" (§2.2 step 3). `Simulation.GetPowerInventory` is probed with the Power capabilities; when it cannot be read and the Profile did not move, the refusal says the use is unknown, and `use_power` says "Nothing was used" only for `invalid_placement`, `ui_changed` and `none_owned`.
- **Placed Powers.** Accepted only on a new Tower of the Power's own `TowerModel` (by name or base id): `GetAllTowers` also lists sub-towers. Refused at once when `TryPlace` left power mode open, read the way `PlaceGhost` reads an Ability's custom mode (Medium: that `TryPlace` leaves power mode on success, §2.3, is a static reading).
- **`PlaceGhostAt`** no longer sets `cursorPositionWorld`; each caller does, so the Ability path proven live (research 07) is unchanged. The Insta Monkey and Geraldo shop item commit now go through it too (they had set only the cursor, §2.3).
- **Profile anomaly.** A Power the game used while the Profile moved by more than one is a success with `anomaly`, not a refusal that would invite a retry.
