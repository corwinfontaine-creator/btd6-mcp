# 06 - Prior art: projects that automate BTD6 or expose it to programs and AI

Researched 2026-12-19. Sources are GitHub repos (read with `gh api`), the Ninja Kiwi EULA as Steam hosts it, and BTD Mod Helper source. All dates are `pushed_at` from the GitHub API on the research date. "No license" means GitHub found no license file, so the code is all rights reserved: we may read it but not copy from it.

Several sources could not be fetched. `support.ninjakiwi.com`, `data.ninjakiwi.com` and `bloonswiki.com` all returned HTTP 403 to WebFetch, and a direct curl of the support article was blocked by this session's permission policy. Claims that rest on those pages are marked UNCONFIRMED.

---

## 1. Summary

- **There is already a BTD6 MCP server, but it works through the screen.** [trqlmao/btd6-bot](https://github.com/trqlmao/btd6-bot) (MIT, created and last pushed 2026-12-19) is a Python XP-farming bot with a local MCP server. It reads the game's memory without writing to it and acts with the real mouse and keyboard. We would be the first to do this from inside the game as a mod. Section 2.1 covers how the two differ.
- **The other "Bloons MCP" is unrelated.** [claytomode/bloons-mcp](https://github.com/claytomode/bloons-mcp) (no license, pushed 2025-11-06) wraps Ninja Kiwi's public **Open Data API** (events, leaderboards) with FastMCP. It has no game control.
- **Most automation is screen-based.** It uses pyautogui or SendInput, OCR or image matching, and hardcoded coordinates. Every one of these projects says it breaks after game updates. The mod approach avoids that whole class of problems.
- **The mod APIs we need are already used in the open.** BTD Mod Helper's own testing API has public static `CreateTowerAt`, `UpgradeTower` and `UpgradeTowerParagon` helpers built on `UnityToSimulation` (`InGame.instance.bridge`). Their defaults skip inventory and placement checks, so we must call them with the checks switched on. Other mods (Timotheeee's `btd6ai`, `TestingConsole`) place towers directly through `TowerManager.CreateTower`, which **does not charge cash**. That is exactly what we must avoid.
- **Ninja Kiwi's EULA (Terms of Service, last updated 2025-03-04) tolerates modified clients for private single-player and private co-op play, at the player's own risk.** The same document forbids autoplay and botting, and says it can segregate (flag) or suspend accounts. Mod Helper defines the modes that get a modded client flagged as races, public co-op and Odyssey.
- **We cannot ship game data.** The EULA says game content is Ninja Kiwi's property. Mod Helper's [btd6-game-data](https://github.com/Btd6ModHelper/btd6-game-data) export has no license, and the fan datasets are AGPL, CC BY-SA or unlicensed. **We should read all tower, upgrade, map and price metadata from the running game.**

---

## 2. Existing projects

### 2.1 MCP servers

| Repo | Last push | License | Approach | Notes |
|---|---|---|---|---|
| [trqlmao/btd6-bot](https://github.com/trqlmao/btd6-bot) | 2026-12-19 | MIT | External Python. Reads the IL2CPP process memory read-only, sends real mouse and keyboard input, runs a FastMCP-style server on `http://127.0.0.1:8765/mcp` or stdio | **The closest prior art. Compare in detail.** |
| [claytomode/bloons-mcp](https://github.com/claytomode/bloons-mcp) | 2025-11-06 | none | Python FastMCP wrapper over Ninja Kiwi's Open Data API, code-generated from `data.ninjakiwi.com` docs | No game interaction. Shows the Open Data API as another possible source for "current events". |

**trqlmao/btd6-bot in detail.** From [`docs/mcp.md`](https://github.com/trqlmao/btd6-bot/blob/77ac375a30/docs/mcp.md), [`docs/how-it-works.md`](https://github.com/trqlmao/btd6-bot/blob/77ac375a30/docs/how-it-works.md) and [`docs/safety.md`](https://github.com/trqlmao/btd6-bot/blob/77ac375a30/docs/safety.md), at commit `77ac375a30`:

- **Tools.** Read-only: `status`, `game_state`, `tower_xp`, `prices`, `account`, `paragons`, `paragon_degree`, `safety_status`, `round_income`, `hero_levels`, `screenshot`. Session control: `start_session`, `pause_session` and others. Direct input: `place_tower`, `upgrade_tower`, `sell_tower`, `click`, `press_key`.
- **Live input is off by default.** The user turns it on with `--live` or `"mcp_live_input": true`. Even then the bot only clicks inside the game window, only while the game has focus, and never while a farming session is driving.
- **Reads memory by class and field name**, not by offsets. Its chain is `InGame`, then `bridge`, `simulation`, `cashManagers`, and so on. It walks IL2CPP's type-definition table from a pointer in `GameAssembly.dll`. This independently confirms the same object graph our mod will use.
- **Reads the account flag** (`Player.IsFlagged`) and refuses to play on a flagged account. It supports single-player only, and its docs say no route into races, bosses or competitive modes "should be added".
- **Security:** it listens on 127.0.0.1 with **no password**, and its docs say "Any program on this PC can reach it". Our token-protected design is strictly better here.
- **Prices:** the bot applies Monkey Knowledge discounts itself, by name (for example `MagicTricks` and `CheaperDoubles`), because the model prices it reads do not include knowledge. **Lesson for us:** inside the game we should ask the game for the final cost (the code that drives the upgrade buttons) rather than recompute discounts. Doc 0x on in-match APIs should confirm the exact method. UNCONFIRMED here.
- **Paragon degree data comes from `GameModel.paragonDegreeDataModel`.** This is useful for our "paragon info" tool.
- **Its menu button positions come from AutoBTD6's layout data.** AutoBTD6 has no license (see 2.2).

**How btd6-mcp differs and what not to duplicate:**

1. **We run inside the game.** We call the simulation through `UnityToSimulation`, with no mouse, keyboard, OCR or window focus needed. The user can keep using the PC, and resolution or UI changes do not matter.
2. **We cover a much broader scope.** Their goal is XP farming with scripted TOML strategies. We expose the whole match surface (abilities, powers, insta-monkeys, targeting, hero panels such as Geraldo, Corvus and Rosalia), menu flow, and account reads, so that Claude plays live.
3. **We are token-authenticated**, where theirs has no password.
4. **We share their safety posture**, which is worth copying as a requirement: refuse competitive and online modes, and expose the account flag read-only. We do not copy their code. Their MIT license would allow it, but their approach is different anyway.
5. **Watch them.** The repo is one day old and moving fast. If they add mod-based control, re-evaluate.

### 2.2 Screen-based bots, macros and RL agents (external programs)

| Repo | Last push | License | Approach | Learn / avoid |
|---|---|---|---|---|
| [ANRAR4/AutoBTD6](https://github.com/ANRAR4/AutoBTD6) | 2025-10-03 | none | Python. Records and replays playthroughs as text, with OCR (`btd6_ocr_net.h5`), `maps.json`, `towers.json` (costs), and per-resolution image areas. Set up for v50.0 | The best-known replay bot. Its README warns Ninja Kiwi "doesn't support modding or use of external scripts for automated farming and may flag or ban accounts". Its playthrough format (place, upgrade and target steps on map coordinates) is a useful idea for a future "run strategy" tool. **No license: copy nothing**, including its coordinate and cost tables. |
| [ZiyaoZh/BetterBTD](https://github.com/ZiyaoZh/BetterBTD) | 2026-12-19 | GPL-3.0 | C#/.NET 10 Windows app. Screen capture, a visual script editor (place, upgrade, wait, ability, round control), `SendInput` or the Interception driver | Active, with a Chinese community. Uses the `.btd`, `.btd6` and `.btd6s` script formats. GPL means we must not copy code into an MIT repo. Using the Interception kernel input driver is the kind of "spoofed input" another bot's safety doc names as riskier. |
| [JSpeleers/BloonsTD6Bot](https://github.com/JSpeleers/BloonsTD6Bot) | 2023-10-03 | Apache-2.0 | Python, pyautogui with fuzzy image matching (insta-monkey farming on Dark Castle) | **Deprecated** by its author, because button and hero images went stale after every update. This is the clearest evidence for the in-process approach. |
| [ysSemanticSystems/BTD6-Autoplay](https://github.com/ysSemanticSystems/BTD6-Autoplay) | 2026-09-22 | MIT | Python. Action scripts plus a neural net that reads the top-left HUD, at fixed 1920x1080 | Hand-maintained upgrade-cost table (`monkey_info.py`). Again, prices go stale. |
| [ysSemanticSystems/BTD6-Sim](https://github.com/ysSemanticSystems/BTD6-Sim) | 2026-09-22 | none | Rust headless rules engine that proposes defenses for BTD6-Autoplay. `data/compiled/game.json` holds "public numbers" with a Blooncyclopedia page cited for each | A pattern for citing a wiki source per value. Not needed by us. |
| [elchupacabra666/btd6-ai](https://github.com/elchupacabra666/btd6-ai) | 2026-09-02 | none | Python. mss, OpenCV and Tesseract OCR for cash, lives and round, Win32 input, evolutionary search | Typical RL-from-pixels setup. Our structured state would make projects like this far easier. That is a possible audience (see Open questions). |
| [chrismaghuhn/bloons-ML](https://github.com/chrismaghuhn/bloons-ML) | 2026-10-27 | none | MaskablePPO on a custom Rust/Python sim. Includes a **MelonLoader + Mod Helper mod** that dumps game models to JSON locally. Its plans list a later "Live-Bridge ... per lokalem Socket" (a local-socket bridge) | Tested on BTD6 57.4, MelonLoader 0.7.2, Mod Helper 3.6.10. Its policy matches ours: "Der Dump ist Material von Ninja Kiwi und wird nicht committet" ("the dump is Ninja Kiwi material and is not committed"), and it says to play modded only offline, with no races, bosses or co-op. A planned local-socket bridge is the nearest RL-side parallel to our API, but it is not built. |
| [AntoineBrossard/BTD6-AI](https://github.com/AntoineBrossard/BTD6-AI) | 2026-01-30 | MIT | Python, plans to train on a remake of the game | Early stage, nothing to reuse. |
| [Griznah/btd6-auto](https://github.com/Griznah/btd6-auto) | 2026-01-11 | GPL-3.0 | Python screen bot | Nothing new. |
| [KreatronOn/btd6_automat](https://github.com/KreatronOn/btd6_automat) | 2026-11-08 | MIT | Python macro library | Nothing new. |
| [blinkywink/rrbtd6](https://github.com/blinkywink/rrbtd6) | 2026-12-18 | MIT | Rust reimplementation of BTD6. Ships **no game data**, extracts it from the user's own copy. Has a `tools/mod/SimRecorder` MelonLoader mod that uses `CreateTowerAt` | Confirms the community norm of "code only, extract locally". |

**Avoid:** [lieRp/one-bloons-td-6-cinnabarore](https://github.com/lieRp/one-bloons-td-6-cinnabarore) describes itself as a "cheat loader — triggerbot, ESP and skin changer". The pattern matches malware-bait repos. Do not download or link it from our docs.

### 2.3 In-game mods (MelonLoader / BTD Mod Helper) that act programmatically

| Repo | Last push | License | What it does | Relevance |
|---|---|---|---|---|
| [gurrenm3/BTD-Mod-Helper](https://github.com/gurrenm3/BTD-Mod-Helper) (`Api/Testing/ModTest.cs`) | 2026-12-16 (latest release 3.6.15, 2026-12-13) | **GPL-3.0** | Automated-testing API with public static helpers `CreateTowerAt`, `UpgradeTower`, `UpgradeTowerParagon`, plus `LoadIntoGame`, `EnsureOnMainMenuWithNoPopUps` | **The primary, maintained reference for the calls we need.** See 3.1. |
| [Timotheeee/btd6_mods](https://github.com/Timotheeee/btd6_mods) (`btd6ai/`) | 2026-06-27 (btd6ai last touched 2026-05-03) | none | An in-game neuroevolution AI. It picks a tower and a track section per round, places and upgrades it, and calls `bridge.StartRound()`, `bridge.SetFastForward(true)`, `bridge.Restart()` and `bridge.GetAllAbilities(false)` | **The earliest known "AI plays BTD6 from inside the mod".** It reads cash through `InGame.instance.bridge.simulation.cashManagers`. It places with `InGame.instance.GetTowerManager().CreateTower(...)` and then checks whether cash dropped. That path is not the player purchase flow, so **we must not use it.** |
| [mend-dev/TestingConsole](https://github.com/mend-dev/TestingConsole) | 2023-08-17 | none | Console commands: `tower spawn`, `cash set`, `round set`, `bloon spawn` | Shows the cheat-style commands that are **out of scope**: setting cash, lives or rounds. |
| [forso4237/GameSaveManager](https://github.com/forso4237/GameSaveManager) | 2026-06-22 | MIT | Saves towers, cash and lives to JSON and restores them into a new game | Restoring cash and towers is a form of state injection. Out of scope. It does show how to serialize tower state, which helps our `get_state` shape. |
| [ixenderous/PlacementHelper](https://github.com/ixenderous/PlacementHelper) | 2026-10-09 | none | Snaps a tower to the nearest valid placement, squeezes and rotates towers | **Useful idea:** a `find_valid_position_near(x, y, tower)` tool would help Claude a lot. Do not copy the code (no license). |
| [Stickans/PixelPerfectPlacement](https://github.com/Stickans/PixelPerfectPlacement) | 2026-12 | MIT | Hold Shift to snap to the tightest legal spot | Same idea. MIT, so it is safer to read for technique. |
| [doombubbles/SacrificeHelper](https://github.com/doombubbles/SacrificeHelper) | 2026-10-13 | GPL-3.0 | Helper for Temple and Paragon sacrifices | Reference for paragon and temple sacrifice previews. GPL: read only. |
| [ThePaperTrailTeam/BloonBook](https://github.com/ThePaperTrailTeam/BloonBook) | 2026-12-09 | GPL-3.0 | Edits the player profile (currencies, unlocks, instas, medals) and has a **file-based "inbox for agents"** checked every 2 s. Targets BTD6 58 | The exact **opposite of our rule** against modifying progression. It shows an agent-facing mod already exists for profile editing. We should say clearly in our README that we do not do this. Its file inbox is a poor transport next to our HTTP design. |
| [MaliciousFiles/EditPlayerData](https://github.com/MaliciousFiles/EditPlayerData) | 2026-12-08 | other | Edits player data | Out of scope, same reason as BloonBook. |
| [Antonzlo/btd6-profiler](https://github.com/Antonzlo/btd6-profiler) | 2026-11-21 | MIT | Times simulation steps and Harmony patches | Handy for checking that our main-thread work stays cheap. |
| [datariot/btd6-mac-mods](https://github.com/datariot/btd6-mac-mods) | 2026-08-27 | none | MelonLoader on Apple Silicon (patched Il2CppInterop) | Mac support is possible but needs a patched runtime. Windows only for v1. |

**No existing BTD6 mod with an HTTP or WebSocket API was found.** The `gh search code` queries `HttpListener BloonsTD6Mod`, `WebSocket BloonsTD6Mod` and `TcpListener BloonsTD6Mod` returned nothing. The GitHub code index is incomplete, so this is "not found", not "proven absent". The nearest are BloonBook's file inbox and bloons-ML's planned socket bridge, which is not built.

---

## 3. What the prior art teaches about the mod-side API

### 3.1 Placing and upgrading through `UnityToSimulation` (Mod Helper ModTest)

Source: [`BloonsTD6 Mod Helper/Api/Testing/ModTest.cs` @ `e24c8982a1` (2026-12-05)](https://github.com/gurrenm3/BTD-Mod-Helper/blob/e24c8982a1/BloonsTD6%20Mod%20Helper/Api/Testing/ModTest.cs). The excerpt is shortened (GPL-3.0, quoted for API shape only):

```csharp
public static TowerToSimulation CreateTowerAt(UnityToSimulation bridge, Vector2 at, TowerModel towerModel,
    bool ignoreInventoryChecks = true, bool ignorePlacementChecks = true, int costOverride = -1)
{
    var inputId = bridge.GetInputId();
    var towerInventory = bridge.Simulation.GetTowerInventory(inputId);
    ...
    bridge.CreateTowerAt(inputId, at, towerModel, ObjectId.Invalid, false,
        new Action<bool>(success => { }),
        ignoreInventoryChecks: ignoreInventoryChecks, ignorePlacementChecks: ignorePlacementChecks,
        costOverride: costOverride);
    ...
}

public static bool UpgradeTower(UnityToSimulation bridge, ObjectId tower, int path)
{
    var result = false;
    bridge.UpgradeTower(bridge.GetInputId(), tower, path, 0, new Action<bool>(success => result = success));
    return result;
}

public static bool UpgradeTowerParagon(UnityToSimulation bridge, ObjectId tower) { ... bridge.UpgradeTowerParagon(bridge.GetInputId(), tower, 0, ...) ... }
```

Takeaways:

- The signature is `bridge.CreateTowerAt(inputId, Vector2 at, TowerModel, ObjectId, bool, Action<bool> callback, ignoreInventoryChecks, ignorePlacementChecks, costOverride)` as of 2026-12. **We must pass `ignoreInventoryChecks: false`, `ignorePlacementChecks: false` and `costOverride: -1`** so that the purchase is a legitimate player purchase. Mod Helper notes that the `ignoreInventoryChecks` parameter "doesn't actually do anything for the base method". That is fine for us, because we want the inventory check to apply. The doc author says the 4th parameter of `UpgradeTower` is `0`. The source shows it but does not name it. UNCONFIRMED: probably a cost override or upgrade index. It must be confirmed by reading the method's signature in our own IL2CPP interop assemblies.
- **Actions may be queued, not immediate.** Mod Helper warns: `if (bridge.actions.Count > 0)` the action "could not be immediately performed". Our API should return a result once the callback fires or the tower appears in `bridge.GetAllTowers()`, not straight after the call.
- **The new tower is found by diffing** `bridge.GetAllTowers()` before and after the call. That is a simple way to return the new tower's id.
- Older code (Timotheeee btd6ai, 2026-05) has a commented-out 7-argument `CreateTowerAt(Vector2, TowerModel, ObjectId, bool, Action, bool, bool)` with no `inputId`. **The signature changed between versions.** Bind against the current interop assemblies, not old examples.

### 3.2 Other bridge calls seen in mods (names as of 2026)

From [Timotheeee/btd6_mods `btd6ai/Main.cs` @ `642ade03bf`](https://github.com/Timotheeee/btd6_mods/blob/642ade03bf/btd6ai/Main.cs). No license, cited for API names only:

- `InGame.instance.bridge.StartRound()`, `SetFastForward(bool)`, `Restart()`, `GetCurrentRound()`, `GetEndRound()`, `GetAllAbilities(bool)`
- Cash: `InGame.instance.bridge.simulation.cashManagers` (a dictionary, value `.cash.Value`)
- `InGame.Bridge.MyPlayerNumber`
- **Anti-pattern:** `InGame.instance.GetTowerManager().CreateTower(model.Duplicate(), new Vector3(x, y, 0), playerNumber, ObjectId.FromData(1), ObjectId.FromData(4294967295))` creates a tower **without the purchase flow**. The mod then has to infer whether cash was spent. Never use this.

### 3.3 Mod Helper's view of which modes get you flagged

Source: [`BloonsTD6 Mod Helper/Extensions/GameExt.cs` @ `35ca175af0` (2026-04-09)](https://github.com/gurrenm3/BTD-Mod-Helper/blob/35ca175af0/BloonsTD6%20Mod%20Helper/Extensions/GameExt.cs):

```csharp
/// Returns whether or not the player's account is currently flagged/hackerpooled
public static bool IsAccountFlagged(this Game game) => game.GetBtd6Player().IsFlagged;

/// Checks if Player is in a game mode that would get them flagged if using mods
public static bool CanGetFlagged(this Game game) => game.IsInRace() || game.IsInPublicCoop() || game.IsInOdyssey();
public static bool IsInRace(this Game game) => SessionData.Instance.IsInRace;
public static bool IsInPublicCoop(this Game game) => SessionData.Instance.IsInPublicCoop;
public static bool IsInOdyssey(this Game game) => SessionData.Instance.IsInOdyssey;
```

**Design implication:** our mod should call `Game.instance.CanGetFlagged()` before any action. If it returns true, the API should refuse actions and say why. It should also report `IsAccountFlagged()` in a read-only `account` or `safety` resource. trqlmao/btd6-bot reads the same `Player.IsFlagged`. Boss events and Contested Territory are not in Mod Helper's list. Whether they are safe is UNCONFIRMED (see Open questions). Being conservative and also refusing bosses and CT is the safer default.

Mod Helper also ships a `CleanProfile` setting (on by default) that "Automatically removes modded information from your profile before the data gets synced to the Ninja Kiwi servers", and adds "This does not broadly prevent hacker pooling" ([`MelonMain.Settings.cs` @ `7d288eb07e`](https://github.com/gurrenm3/BTD-Mod-Helper/blob/7d288eb07e/BloonsTD6%20Mod%20Helper/MelonMain.Settings.cs)). So **Mod Helper itself does not protect against flagging.** Our README must not suggest otherwise.

---

## 4. Ninja Kiwi's official stance

### 4.1 Terms of Service / EULA (primary)

Source: the Ninja Kiwi EULA hosted by Steam for BTD6, [store.steampowered.com/eula/960090_eula_0](https://store.steampowered.com/eula/960090_eula_0). It is titled "Terms of Service and Privacy Policy", and the Terms of Service were **last updated March 4, 2025**. Short quotes (copyright limits):

- **Eligibility and Use, clause (k):** "You will only connect to the Application, Ninja Kiwi Login, and Services through legitimate, unmodified clients". The clause goes on to say that modified-client activity leads to "automated or manual segregation and/or suspension" of the account. It also says, "For clarity use of modified clients is tolerated for private single player use and private co-op games", subject to the same risk, with appeals to community management. The quoted fragments come from a WebFetch extraction of that page.
- **Limited License:** it prohibits, without Ninja Kiwi's express written consent, "any attempts to modify, hack, cheat, autoplay, bot, datasniff, data capture, interfere with, disrupt", among other things. Such attempts end the limited license and can lead to segregation or suspension.
- **Virtual Currency and Premium Items:** virtual currency and items are for use "within the Application" only and are non-transferable. Selling, exchanging or transferring currency, items or progress "will not be tolerated by Ninja Kiwi and will lead to suspension". The page never uses the words "Monkey Money", but Monkey Money is this game's virtual currency.
- **Ownership:** game content "remains the exclusive property of Ninja Kiwi Limited" (Limited License). This matters for data shipping (section 5).

What this means for btd6-mcp:

- **Online modes:** only *private* single-player and *private* co-op are tolerated with a modified client. Public co-op, races, Odyssey (Mod Helper's list), and to be safe also bosses, CT and leaderboard events should be refused by the mod.
- **Leaderboards:** the ToS has no clause about leaderboards specifically. Their effect comes from flagging: flagged players are segregated. Community sources say flagged accounts are kept out of competitive events and leaderboards, and are matched only with other flagged players in co-op. This is UNCONFIRMED from a Ninja Kiwi page; it comes from trqlmao/btd6-bot `docs/safety.md` and the Bloons wiki. The user earlier said leaderboard concerns are about mod-manipulated scores, which matches this.
- **Monkey Money and progression:** the ToS forbids trading or transferring currency and progress. Our plan only reads account data and spends earned currency through the game's normal purchase flows. That fits the "private single player use" tolerance better than profile editors like BloonBook do. Still, **"autoplay, bot" is listed as prohibited without consent.** An AI that plays matches is plausibly "autoplay" under that wording. We cannot remove that risk, only disclose it. The README needs a clear warning that this can get an account flagged or suspended, and should suggest a separate account, which Ninja Kiwi's own support article recommends (see 4.2).

### 4.2 Support article "Account Flagged for Hacking" (UNCONFIRMED wording)

URL: [support.ninjakiwi.com/hc/en-us/articles/8174850681745-Account-Flagged-for-Hacking](https://support.ninjakiwi.com/hc/en-us/articles/8174850681745-Account-Flagged-for-Hacking). It returned HTTP 403 to WebFetch, and a direct fetch was blocked by this session's permissions. **A human should open it and confirm the wording.** According to a search engine's summary of the page:

- using any mods, "even ones that don't directly affect gameplay such as 4x speed", can get an account flagged;
- flagged players cannot take part in certain online features;
- flags are not removed just because the player has stopped using mods;
- Ninja Kiwi suggests a second account for modding, and to contact Support if the player thinks the flag is unfair.

The Bloons Fandom wiki "Hacking" page says Ninja Kiwi has stated that mods are not officially supported but that the studio is not against them, "provided they are not used to cheat in competitive events". This is secondary, and the original statement was not located.

---

## 5. Data sources: what we may ship and what must be read at runtime

| Source | License / terms | May we ship it? |
|---|---|---|
| The game's own models (`GameModel`, `TowerModel`, `UpgradeModel`, maps), read at runtime by our mod | Ninja Kiwi property (EULA, Limited License) | **Read at runtime only. Never commit dumps.** This is the norm across the community (bloons-ML, rrbtd6). |
| [Btd6ModHelper/btd6-game-data](https://github.com/Btd6ModHelper/btd6-game-data) (Mod Helper "Export Game Data" output: Towers, Upgrades, Maps, Rounds, Knowledge, Powers, GeraldoItems, `paragonDegreeData.json`, `textTable.json`; updated for 58.1 on 2026-12-04) | **No license**, and the content is Ninja Kiwi's | No. It is fine to *read* while developing, to learn schema and field names, and to write tests against the shape. Do not copy it into the repo. |
| Mod Helper's export command ([`Api/Commands/Export/ExportGameDataCommand.cs`](https://github.com/gurrenm3/BTD-Mod-Helper/blob/b90ca29e73/BloonsTD6%20Mod%20Helper/Api/Commands/Export/ExportGameDataCommand.cs)) | GPL-3.0 code | We can tell users to run it locally if they want offline data. We cannot copy the code into MIT. |
| [hemisemidemipresent/cyberquincy](https://github.com/hemisemidemipresent/cyberquincy) `jsons/` (Discord bot tower info) | AGPL-3.0, with the underlying data being NK's | No. AGPL is incompatible with MIT, and the data rights are NK's anyway. |
| AutoBTD6 `towers.json` and `maps.json`, BTD6-Autoplay `monkey_info.py` | No license / MIT, and the values are NK's | No. They go stale too. |
| Bloons Fandom wiki (bloons.fandom.com) | Fandom text is usually CC BY-SA 3.0 (UNCONFIRMED for this wiki) | Share-alike would be inconsistent with an MIT repo. **Do not ship.** Linking is fine. |
| Blooncyclopedia (bloonswiki.com) | UNCONFIRMED (403 when fetched) | Do not ship. Linking is fine. |
| Ninja Kiwi Open Data API (`data.ninjakiwi.com`) | Terms UNCONFIRMED | Call it at runtime for public event info, as claytomode/bloons-mcp does. **This is the planned source for "current events" in v1** (doc 04 §6). |

> **Correction (synthesis pass, 2026-12-19).** This row first said the API returned 403 and that in-game reads cover "current events". Both were wrong. The 403 came from WebFetch only. A plain `curl` GET of `https://data.ninjakiwi.com/btd6/races`, `/bosses`, `/ct`, `/odyssey` and `/challenges/filter/daily` returned HTTP 200 on 2026-12-19, re-checked in the synthesis pass. Doc 04 §6 found no confirmed in-game "list active events" API. Nothing is shipped either way, because the data is fetched live.

**Conclusion:** btd6-mcp ships **no game data.** Every name, cost, upgrade tree, map, path geometry and placement rule comes from the live `GameModel` through the mod. Our own code may contain only identifiers we need to refer to things, such as tower ids like `DartMonkey`, which are unavoidable API keys. Tests should use small hand-made fixtures, not exported game JSON.

**Licensing note for our MIT repo (follow-up for the architecture doc):** BTD Mod Helper is **GPL-3.0**. Our mod references Mod Helper at compile time and loads it at runtime. Many Mod Helper mods use MIT (for example GameSaveManager and PixelPerfectPlacement), so the community treats this as acceptable. Strictly speaking, whether a plugin that links a GPL library can be MIT is a legal question we have not settled. Options: (a) keep MIT and treat Mod Helper as a separately distributed dependency, as the community does; (b) license only the C# mod as GPL-3.0 and keep the TypeScript server MIT; (c) avoid Mod Helper and use plain MelonLoader (Apache-2.0) plus the Il2CppInterop assemblies. This is UNCONFIRMED legally and needs a decision.

---

## 6. Lessons, condensed

1. **In-process beats screen scraping.** Every screen bot reports breaking on updates (JSpeleers deprecated, Autoplay "last verified 2020", AutoBTD6 pinned to v50). Our mod reads names and costs from the game, so updates break only renamed members.
2. **Use the player purchase path.** Call `bridge.CreateTowerAt`, `UpgradeTower` and `UpgradeTowerParagon` with checks on and no cost override. Never call `TowerManager.CreateTower` directly. Wait for the action queue or callback before answering.
3. **Gate on the mode.** Refuse when `CanGetFlagged()` is true. Expose `IsAccountFlagged()` read-only. Consider also refusing boss, CT and other leaderboard events.
4. **Authenticate the local API.** The closest competitor has none.
5. **Do not edit the profile.** BloonBook, EditPlayerData and TestingConsole already cover that space, and it is the space our rules exclude.
6. **Placement help is valuable.** A "nearest valid position" query (an idea from PlacementHelper and PixelPerfectPlacement) and a "can place here?" check (btd6-bot hovers before placing) should be MCP tools.
7. **Ask the game for final prices.** Do not re-implement Monkey Knowledge discounts as btd6-bot did.
8. **Disclose ToS risk prominently.** AutoBTD6, btd6-bot and bloons-ML all lead with a flag or ban warning.

---

## Open questions

1. **Exact wording of NK's support article** "Account Flagged for Hacking" (8174850681745). It was blocked here. A human should open it and confirm the "4x speed" sentence, the second-account advice and the effects of a flag.
2. **Does an AI "autoplay" in private single-player count as prohibited "autoplay, bot"** under the Limited License, given clause (k)'s single-player tolerance for modified clients? This is ambiguous in the ToS and cannot be resolved without Ninja Kiwi. We disclose the risk; asking Ninja Kiwi support for written consent is an option.
3. **Are Boss events, Contested Territory, Daily and Advanced Challenges, and Odyssey flag-sensitive?** Mod Helper lists only races, public co-op and Odyssey. The safe choice is to refuse every mode with a leaderboard. Doc 0x (menu and modes) should identify how to detect each mode (`SessionData.Instance.*`, `InGameData.CurrentGame.*`). UNCONFIRMED.
4. **What is the 4th integer parameter of `UnityToSimulation.UpgradeTower`?** Mod Helper passes `0`. Check the generated interop signature for v58.x.
5. **Does `bridge.CreateTowerAt` with `ignorePlacementChecks: false` reject invalid spots synchronously** (callback `false`), or does it queue the action? This decides how our API reports placement failures.
6. **GPL vs MIT** with BTD Mod Helper as a dependency (section 5). Decide before the first public release.
7. **Ninja Kiwi Open Data API terms** (`data.ninjakiwi.com`): rate limits and attribution. Only relevant if we later add out-of-game event data.
8. **trqlmao/btd6-bot is one day old.** Re-check before launch whether it has added mod-based control or a token, so that our README's comparison stays accurate.
9. **Licenses of the Bloons Fandom wiki and Blooncyclopedia** are UNCONFIRMED. This only matters if we ever want to ship wiki text, which we do not plan to.
