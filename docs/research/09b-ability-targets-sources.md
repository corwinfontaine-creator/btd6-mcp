# 09b - Ability Targets still open: published sources (2026-12-20)

Desk research only. Nothing here was run in the game, and no repo code changed. The question: for each targeted Ability the mod does not yet drive (position targets are degraded, tower-then-position and multi-point targets are `other`), who grants it, how a player aims it, its range, whether Sandbox allows it, and the cheapest way to try it live. It also asks whether Overclock may target its own Engineer.

Sources, in order of weight:

1. **Live findings in [07](07-prototype-findings.md)**, which win over everything below.
2. **blinkywink/rrbtd6** @ `f7a17e4` (2026-12-19), a clone of the BTD6 58.2 sim. Its notes are marked VERIFIED-DECOMP or HYPOTHESIS against 58.2 addresses. It is the only published source on the input classes, but it is still a third party's reading, not proof from our own run. Cited as `rrbtd6:<path>`, at `https://github.com/blinkywink/rrbtd6/blob/f7a17e46feefe38332f12a74d30d6975b2b99e4f/<path>`.
3. **Bloons Wiki** (bloons.fandom.com), read through `api.php?action=parse&prop=wikitext` on 2026-12-20. Every page is cited with its revision (`?oldid=`). The wiki covers game rules and UI well and quotes Ninja Kiwi patch notes. It says nothing about classes.
4. **Timotheeee/btd6_mods**, `old broken mods/doorgunner_everything/Main.cs`. It only shows that the classes `DoorGunnerInput`, `Deploy` and `Redeploy` exist as Harmony targets in a recent build.

Wiki pages are given as `W:<title>@<oldid>`, i.e. `https://bloons.fandom.com/wiki/<title>?oldid=<oldid>`.

## 1. Overclock on its own Engineer: allowed

- The wiki says it twice. Strategy: "An Overclock Engineer Monkey can Overclock itself for boosted attack speed". Trivia: "In BTD6, Overclock can overclock itself" (unlike BTD5 Mobile). Source: W:Overclock_(BTD6)@473542.
- The v47.0 patch note, quoted on the same page and on W:Ultraboost@473543, removed sentries as Overclock targets because "you can overclock the engineer itself to create more sentries instead" (Ninja Kiwi). Ultraboost's gallery also has an "Ultraboost activating Ultraboost and targeting self" screenshot.
- rrbtd6:docs/dev/research/owner-requests.md (Engineer entry) gives the targets as `TapTowerAbilityBehavior.IsBanned (@0x180e5dcb0)` "the user itself allowed".
- **Conclusion:** our validTargets list is right to include the Engineer (#393). Self-Overclock is a documented, intended target. Still worth one live check for the receipt (`selectedTower` = the Engineer, `mutatedWith Overclock` on it).
- Side facts on the same page: Overclock has a 45 s cooldown and starts with **15 s of it left** (an HTML comment on the page). That matches the 14.9 s observed live in 07. Since v47.0, Engineer sentries are not valid targets. Since v37.3, Beast Handler birds are not either.

## 2. Per Ability

Costs are Medium. Sandbox starts with $9,999,999, so cost only matters as the "unlock" XP gate (section 3). "XP" is the tower XP needed to unlock the upgrade on the Profile.

| Ability | Granted by | What the player does | Range / limits | Sandbox |
|---|---|---|---|---|
| **Darkshift** | Super Monkey **0-0-3 Dark Knight** (5,600 + base 2,500 + 0-0-1 Knockback 3,000 + 0-0-2 Ultravision 1,200; 6,500 XP for Dark Knight) | Press the Ability, then **one tap at a point**. The Super Monkey teleports there after about 0.25 s. | Only within its **own range** (53 base; 0-2-3 travels further). **Land only**, needs space for the footprint. 20 s cooldown. | Yes, if the upgrades are unlocked |
| Darkshift (global) | **0-0-4 Dark Champion** (55,555; 47,500 XP), **0-0-5 Legend of the Night** | Same: one tap at a point | **Anywhere on screen** on land with space (inferred: `restrictToTowerRadius` off; not checked) | Yes, if unlocked |
| **Mega Mine** | **Admiral Brickell, level 10** | Press, then **one tap at a point in water** | **Any water area** on the map (global). 60 s cooldown (50 s at L11, 40 s at L16). Mine lasts 4 rounds / 120 s | Yes, but Brickell needs the hero bought (Level 35 + 5,000 MM) **and water to stand on: Monkey Meadow has none** |
| **Spirit Walk** | **Corvus, level 7** | Press, then **one tap at a point** ("teleports him to any valid location like Dark Champion's improved Darkshift") | Global, any valid (placeable) spot. 20 s cooldown | Yes, with Corvus bought (Level 35 + 7,000 MM) |
| **Volant Strike** (not in our list) | **Dan D'Monke, level 7, Masqued Macaque form** (Level 3 Transform swaps forms) | Press, then **one tap at a point**. He leaps there (Darkshift-style) and smashes: 75 dmg, 35 pierce, stun | Global, any valid spot | Yes, with DanD bought (Level 35 + 7,000 MM since 2026-06-17) |
| **Redeploy** | Heli Pilot **0-4-0 Support Chinook** (9,500 + 0-1-0 300 + 0-2-0 600 + 0-3-0 3,500 + base 1,600; 15,000 XP). Also **0-5-0 Special Poperations** (30,000; 40,000 XP) | Press, then **tap a highlighted tower, then tap (or drag-and-drop) the drop point**. The heli flies over and carries it | Any distance. Not onto temporary land or water. Banned: Aces, Helis, Farms, Villages, Sun Temple/TSG, Carrier, Beast Handler, Paragons, Lakes/Pontoons, Geraldo items, Rosalia, sub-towers. 45 s cooldown (15 s at 0-5-0), **15 s initial**. Usable between rounds | Yes, if unlocked |
| **Reposition** (not in our list) | **Dan D'Monke, level 7, normal form** | Same as Redeploy: pick a tower ("including himself"), then a point | Wiki: "mechanically identically to Support Chinook" but faster | As DanD above |
| **Door Gunner** | **0-5-0 Special Poperations + the "Door Gunner" Monkey Knowledge** (Military, 14 points, Charged Chinooks, 1,000 MM) | **Two Abilities over time:** press Door Gunner and **tap a tower** (the heli picks it up, and it keeps shooting while carried); later press **Deploy** and **tap a point** to drop it | Tier 4 and below only (no T5, heroes or paragons). Shares a 60 s cooldown with Redeploy | Yes, if the upgrade and the MK are unlocked (MK can be toggled off globally) |
| **Ambush Tech** | Not a tower: the **Tech Bot Power + "Ambush Tech" MK** (Powers, 3 points, 250 MM) | Link the Tech Bot to a tower, then use the Tech Bot's extra **target-priority button** to **pick a track area**. The bot fires the linked Ability when Bloons enter it | Unlinking clears the area | Tech Bots work in Sandbox since **v53.0** if one is owned |
| **Carpet Bomb** | Ace Paragon **Goliath Doomship** (one each of 5-0-0, 0-5-0, 0-0-5 on screen; 900,000) | The Ability press itself takes **no** aim. The path is set beforehand with the **Set Linear Path** targeting button: **two points**, start and end | Path at least **100 units** long. Defaults to the primary diagonal. 60 s cooldown, full initial cooldown | Only if a Goliath Doomship was **built in a normal game first** (Paragons in Sandbox since v39.0) |

Sources for the table:

- Darkshift: W:Dark_Knight@475912 (infobox range 53, "teleport to anywhere within its range", "any land location within its immediate range", 20 s), W:Dark_Champion@475911 ("any land location on screen, given there is space"), W:Legend_of_the_Night@477669 (infinite Darkshift range). The fields `placementZoneAssetRadius`, `restrictToTowerRadius` and `towerSpawnDelay` come from rrbtd6:renderer/src/data.rs (`struct Darkshift`) and rrbtd6:tools/assets/build_game_data.py (`DarkshiftModel`). The helper keys `DarkKnightDarkshift` (x-x-3) and `DarkChampionDarkshift` (x-x-4/5) come from rrbtd6:docs/dev/research/owner-requests.md.
- Mega Mine: W:Admiral_Brickell_(BTD6)@475583 ("deploys a Mega Mine onto any water location", the cooldowns, "Requires water to place"). rrbtd6 says it is `PlaceProjectileAtModel`, aimed through `DeployInput` with helper text "MortarMessage" (owner-requests.md; build_game_data.py). W:Tech_Bot@476911 v19.0: a Tech Bot re-fires Mega Mine "on the same spot that was last targetted".
- Spirit Walk: W:Corvus_(BTD6)@478898 (Level 7 entry, "The Spirit Walk ability has a cooldown of 20 seconds"). rrbtd6:docs/dev/research/heroes.md (P-AREAFIRST) shows Spirit Walk's destination going through `Map.CanPlace`, so an unplaceable point is refused like a tower placement.
- Dan D'Monke: W:Dan_D'Monke@477147 (Level 7 entry and intro). rrbtd6:docs/dev/research/heroes.md (P-DARKSHIFTFINISH / P-DARKSHIFTHIDE): Volant Strike is a `Darkshift` with `createProjectileOnFinish` (LeapingSmash).
- Redeploy: W:Support_Chinook_(BTD6)@470881 (Redeploy section, ban list, 45 s, 15 s initial, "can also be allowed to be used during the break between rounds"), W:Special_Poperations@478849 (15 s cooldown), W:Redeployment@351891. On 58.2 mechanics, rrbtd6:docs/dev/research/recording-rules.md (AbilitySpec.ui) and rrbtd6:docs/dev/research/sim/redeploy.md say: `RedeployInput.CursorDown` picks only a listed tower, `RedeployInput.Update` enters tower-placement mode with a copy of that tower's model, `InputManager.TryPlace` -> `CanPlaceTowerAt` -> `RedeployInput.TowerPlacementSuccess` sends **one** `ApplyCustomInputData{objectIdValue = tower, vector2Value = point}`, and `Redeploy.Activate` -> `StartRedeploy(point)`. `Redeploy.IsBanned` has the ban lists (`towerBanList` adds MonkeyAcademy, PetRabbitBase, DungeonStatue and PortableLakePro). `Redeploy.Activate` does not check the ban itself, because the UI already filtered the list.
- Door Gunner: W:Door_Gunner@472408 (MK cost, prerequisites, pick-up rules, shared 60 s cooldown) and W:Special_Poperations@478849 (gallery: "Door Gunner Pickup Ability" and "Door Gunner Deploy Ability"). rrbtd6:docs/dev/research/recording-rules.md: `DoorGunner.Activate` takes the tower from `rData.objectIdValue`, and `Deploy.Activate` drops at `rData.vector2Value`. Each is a separate Ability with its own `ApplyCustomInputData`. The MK sets `RedeployModel.isDoorGunnerActive` (rrbtd6:tools/assets/mk_mutate.py, `DoorGunnerModModel`). This fits 07's static read: `DoorGunnerInput` picks in `CursorDown`.
- Ambush Tech: W:Ambush_Tech@388805, W:Tech_Bot@476911 (v53.0 Sandbox note; also: Tech Bot never fires Redeploy, Blood Sacrifice, Door Gunner or Darkshift). rrbtd6:renderer/src/hud.rs lists TSM themes `TechBotAmbushTech` and `TechBotAmbushNetwork` among its point themes. So this is a TSM target-type button, which fits 07 ("the sim opens a Targeting Mode itself").
- Carpet Bomb: W:Goliath_Doomship@473266 (Carpet Bomb section; "A valid path must be at least 100 units long"), W:Set_Linear_Path@392181. rrbtd6:renderer/src/hud.rs hides or shows the TSM button `MonkeyAce/ButtonGroup/ParagonCarpetBombSelectMultiPoint`. So **`ParagonCarpetBombSelectMultiPoint` is a target-type button on the tower panel, not the Ability's input**. rrbtd6:docs/dev/history/sim-fixes-done.md (P-PATROL, VERIFIED-DECOMP 58.2): `SelectMultiPointInput` takes two points, checks each with `IsPositionValid`, and sends them together after the second through `ApplyTargetTypeData` (Bloonscrapper's Patrol Points use the same input).

## 3. Sandbox rules that matter for a live run

From W:Sandbox_Mode@475578 unless noted:

- **Sandbox is unlocked per map and difficulty.** For Easy or Hard you must beat the map on that difficulty. For Medium you must beat it on Medium and then beat **Reverse** too. Player level does not matter.
- It starts with **$9,999,999 and 999,999 lives**, and both can be edited. Prices follow the chosen difficulty.
- You can buy "any kind of tower type and upgrade, **as long as the upgrades … are unlocked**", so the Profile's tower XP unlocks apply. Heroes must be **owned** (W:Heroes_(BTD6)@476559 has the unlock costs).
- **Paragons** (v39.0) and the VTSG (v49.0) work only after being **made once in a normal game**. **Powers**, Tech Bot included, are free in Sandbox since v53.0 if at least one is owned.
- **Hero levels can be bought with in-game cash** in any game ("they can also be upgraded instantly for a sum of in-game cash", W:Heroes_(BTD6)@476559). So Brickell L10, Corvus L7 and DanD L7 are a few clicks in Sandbox.
- **Monkey Knowledge** can be switched off (all of it, and per point since v57.0; W:Monkey_Knowledge_(BTD6)@478594). The wiki does not say whether Sandbox ignores it. Door Gunner and Ambush Tech need it **on** and the points **bought**. Inferred: it applies as in any game. Unverified.
- The Sandbox panel has **Reset Abilities** (v9.0), which resets every tower's cooldowns. That gets around both traps in 07: the start cooldown, and cooldowns that tick only during a Round. Whether a reset counts as "ready" for `IsReady`/`CanUseAbility` is unverified.

## 4. Cheapest live setups

Monkey Meadow (`Tutorial`) is all grass with **no water** (W:Monkey_Meadow@474066 infobox "Water? = No"; "no space for water towers").

| Ability | Monkey Meadow Sandbox setup | Profile needs |
|---|---|---|
| Overclock on itself | Engineer 0-4-0, then Overclock with `onTower` = its own id | Overclock unlocked (14,000 XP) |
| Darkshift (in range) | Super Monkey 0-0-3 (or 0-2-3 for more range), target a grass point inside range 53 | Dark Knight unlocked (6,500 XP) |
| Darkshift (global) | Super Monkey 0-0-4 | Dark Champion (47,500 XP) |
| Spirit Walk | Corvus, buy levels to 7 | Corvus owned |
| Volant Strike / Reposition | DanD, level 7. Transform (L3) chooses the form | DanD owned |
| Redeploy | Heli Pilot 0-4-0 plus any small tower (Dart Monkey). Pick the Dart, drop it on grass | Support Chinook (15,000 XP) |
| Door Gunner | Heli Pilot 0-5-0 plus a Dart Monkey, Door Gunner MK on | Special Poperations (40,000 XP) and the MK |
| Ambush Tech | Tech Bot power linked to the Engineer, Ambush Tech MK on | A Tech Bot owned and the MK |
| Carpet Bomb | 5-0-0, 0-5-0 and 0-0-5 Aces, then the Paragon | Doomship built once in a normal game |
| **Mega Mine** | **Not on Monkey Meadow.** Use a water map whose Sandbox is unlocked. Untested alternative: a Portable Lake power, if Brickell may stand on it and it counts as "water area" | Brickell owned |

## 5. What this means for the open items (inference, not proof)

- **Position targets (Darkshift, Spirit Walk, Volant Strike, Mega Mine)** take one point, so they fit `prim.PrimeAbility.position` as built. The checks to expect: Dark Knight only within its range, and every one of them only on a placeable spot (land; water for Mega Mine). Run the live check on Dark Knight 0-0-3 first: it is cheap, on land, and on Monkey Meadow.
- **Redeploy (and DanD Reposition)** takes a tower and a point in **one** `ApplyCustomInputData` (rrbtd6). The UI path goes through tower-placement mode (`TryPlace` -> `TowerPlacementSuccess`), not `CursorUp`, so the `Commit` pattern from Overclock does not carry over as is.
- **Door Gunner** is two Abilities: a tower target (DoorGunner), then later a point (Deploy). Each could map as one target, but the tower pick runs in `CursorDown` (07).
- **Carpet Bomb's two points** belong to a **targeting button** (`SelectMultiPointInput`, `ApplyTargetTypeData`), not to the Ability. The Ability itself may need no target. Unverified: what `GetCustomInputClass` returns for the Carpet Bomb Ability.
- **Ambush Tech** is also a targeting-button area on the Tech Bot. Neither belongs to `use_ability`'s Ability Target.
- Not found in any source: Darkshift's own start cooldown, whether Mega Mine or Spirit Walk can be used between rounds (rrbtd6 lists Take Aim, Darkshift and Mega Mine among the Abilities with `canActivateBetweenRounds`), and how Bloonscrapper's Scrap Launch (0-4-0, v58.0) picks its target ("impacts the target", W:Bloonscrapper@478936).

## 6. Other targeted Abilities in 58.x (tower targets, for completeness)

- Adora **Blood Sacrifice** (`BloodSacrificeInput`), Desperado 0-3-0 **Deadeye** / 0-4-0 Bounty Hunter **Take Aim** (`TakeAimModel`, a tower target; W:Desperado@478087), and the Tech Bot link. All take a tower (rrbtd6:docs/dev/research/recording-rules.md lists the CIData classes Redeploy / Overclock / DoorGunner / BloodSacrifice / TechBot / BeastHandler).
- Point inputs that are **targeting modes, not Abilities**: Beast Handler leash (`DeployInput`), Mortar and other `SelectPointInput` targets, Heli Lock in Place / Patrol Points, Bloonscrapper x-x-3+ Patrol Points (`SelectMultiPointInput`), Ace Set Linear Path.
- The **Portable Lake Pro "Hovercraft"** power (v56.0) has its own DoorGunner (tower) and Deploy (point) Abilities (rrbtd6:docs/dev/VISUALS.md; W:Portable_Lake_Pro_(BTD6)@474979, where the wiki page is unfinished).
