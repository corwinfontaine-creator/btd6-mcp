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
