# btd6-mcp

Lets an AI agent see and play Bloons TD 6 the way a player does: read what is on the board and in the player's account, and take the actions a player could take, nothing more.

## The match

**Match**:
One playthrough of a **Map** at a **Difficulty** and **Mode**, from the first **Round** until it is won, lost or abandoned. A restart begins a new **Match**.
_Avoid_: Game (ambiguous with the application), session, run

**Map**:
The board a **Match** is played on: its **Track**, its terrain and its **Placement Areas**.
_Avoid_: Level, stage

**Difficulty**:
Easy, Medium, Hard or Impoppable: the tier that sets prices and the number of **Rounds**.

**Mode**:
The rule set chosen within a **Difficulty** (for example Standard, CHIMPS, Deflation, Sandbox), together with the event a **Match** belongs to, if any (a race, a boss event, an Odyssey, a co-op lobby).
_Avoid_: Game type, challenge (a Challenge is one kind of **Mode**)

**Round**:
One wave of bloons, numbered from 1 as the player sees it. A **Match** is won by surviving its last **Round**; past that is **Freeplay**.
_Avoid_: Wave, level

**Freeplay**:
The **Rounds** after a won **Match**, played on for no further reward.

**Cash**:
Money earned and spent inside one **Match**. Gone when the **Match** ends.
_Avoid_: Money, gold, coins (confusable with **Monkey Money**)

**Lives**:
How many bloon layers may leak before the **Match** is lost.
_Avoid_: Health, HP

**Track**:
The path or paths bloons follow across a **Map**.
_Avoid_: Lane, road, route

**Placement Area**:
A region of a **Map** with one terrain kind (land, water, track, blocked) that decides which **Towers** may stand there.

**World Position**:
A point on a **Map** in the game's own board coordinates, origin at the centre, independent of window size. Every position this project talks about is a **World Position**.
_Avoid_: Screen position, pixel, coordinates (unqualified)

**Screen**:
The view the player is on: the title screen, a menu (main menu, map select, hero select, Monkey Knowledge), loading, in a **Match**, or the victory or defeat view.
_Avoid_: Page, scene, menu (a menu is one kind of **Screen**)

**Turn Report**:
What Claude is told after any call made during a **Match**: the outcome, the **Cash**, **Lives** and **Round**, and what changed on the board since the previous **Turn Report**, including changes Claude did not cause.
_Avoid_: State dump, status

## Towers

**Tower**:
A monkey or hero standing on the **Map** in the current **Match**, identified by a **Tower Id**.
_Avoid_: Unit, monkey (when the placed thing is meant)

**Tower Type**:
A kind of **Tower** that can be placed, such as Dart Monkey or a specific **Hero**, with its base cost and **Upgrade Paths**.
_Avoid_: Tower model, tower class

**Tower Id**:
The number that names one **Tower** for the life of its **Match**. Never reused within a **Match**; meaningless in any other.

**Upgrade Path**:
One of a **Tower Type**'s three upgrade lines (top, middle, bottom), each with five **Tiers**.
_Avoid_: Branch, lane, crosspath (a crosspath is a combination of paths)

**Tier**:
How far a **Tower** has been upgraded along one **Upgrade Path**, from 0 to 5. A **Tower**'s tiers are written top-middle-bottom, as in 2-0-4. In a **Match**, only one **Tower** of each **Tower Type** may reach Tier 5 on each **Upgrade Path**: a second one is refused as taken (`tier5_taken`), not as locked.
_Avoid_: Level (reserved for **Heroes**)

**Paragon**:
The single sixth-tier form a **Tower Type** can reach by merging the player's **Towers** of that type, with a **Paragon Degree** from 1 to 100.

**Paragon Degree**:
The strength rating of a **Paragon**, set by what was sacrificed to make it.

**Hero**:
A special **Tower Type**, at most one per **Match**, that gains **Hero Levels** on its own instead of being upgraded through **Upgrade Paths**.

**Hero Level**:
A **Hero**'s progress from 1 to 20 within one **Match**.
_Avoid_: Tier, rank

**Selected Hero**:
The **Hero** the **Profile** brings into new **Matches**, chosen on the hero select **Screen** and recorded in the **Profile** (the game's `ProfileModel.primaryHero`, a **Hero**'s tower id such as `Quincy`). That **Screen** shows its Select button only while the **Hero** it shows is not the selected one; for the selected one the button is gone and the word "Selected" is plain text. `get_profile` reports it, and `choose_hero` takes the **Profile**, not the button, as proof that a **Hero** is selected.
_Avoid_: Active hero, equipped hero

**Hero Tile**:
One **Hero**'s button in the list on the hero select **Screen**; pressing it shows that **Hero**'s details and select button. The mod names a tile by the **Hero**'s id (`hero:<towerId>`), since every tile shares one GameObject path.
_Avoid_: Hero button, hero card

**Targeting**:
The rule a **Tower** uses to pick which bloon to attack (First, Last, Close, Strong, or a type-specific rule).
_Avoid_: Target priority, AI mode, targeting mode (that is an **Ability**'s **Targeting Mode**)

**Ability**:
An activated effect a **Tower** gains from an upgrade or **Hero Level**, usable again after a cooldown. Some need an **Ability Target**.
_Avoid_: Skill, active

**Ability Target**:
What the player must pick after pressing an **Ability** before it fires: nothing; a **Tower** (Overclock, Ultraboost, Blood Sacrifice, Door Gunner's pick-up); a **World Position** (Darkshift; probably Mega Mine, and maybe Spirit Walk, which are not yet confirmed); or a **Tower** then a **World Position** (Redeploy: the **Tower** to carry, then where to drop it). The game shows which **Towers** are valid targets, and checks a position the way it checks a placement. A click on an invalid target does nothing, and the **Ability** stays unused. How the pick is committed differs by **Ability**: most take a **click**, committed when it is released; Door Gunner a **press**, committed when it goes down; Darkshift (and, by a static read, Mega Mine) the **Placement Ghost**; Redeploy a **press-then-place**: a press on the **Tower**, then the **Placement Ghost** at the drop point. Several points (Carpet Bomb's path) and Ambush Tech's area are not **Ability Targets**: the game sets them beforehand through a **Tower**'s own buttons, and pressing the **Ability** takes no aim.
_Avoid_: custom input, CIData, ability position (game-internal or wrong: Overclock takes a **Tower**, not a position)

**Placement Ghost**:
The see-through copy of a **Tower** that follows the pointer while the player places it, coloured by whether the spot is valid; a click puts the **Tower** there if the game's placement checks pass. Some **Ability Targets** reuse it: the game shows the ghost of the **Tower** being moved and commits the point only when it would place there.
_Avoid_: placement mode, preview, ghost the game shows

**Targeting Mode**:
The input mode the game enters when an **Ability** with an **Ability Target** is pressed: it waits for the player's click on the target, shows the valid **Towers**, and closes once a click lands on a valid one (or when cancelled).
_Avoid_: custom mode, CustomInput (game-internal), targeting (that is a **Tower**'s **Targeting**)

**Hero Panel**:
A **Hero**'s own in-match controls beyond **Abilities**, such as Geraldo's shop, Corvus's spellbook or Rosalia's modes.

## Account

**Profile**:
The player's persistent account data across **Matches**: currencies, unlocks, owned items and history. This project reads it and never writes to it directly.
_Avoid_: Account, save, player data

**Monkey Money**:
The **Profile** currency earned from **Matches** and spent in menus.
_Avoid_: MM in prose, money, cash

**Monkey Knowledge**:
Permanent **Profile** bonuses bought with Knowledge Points.
_Avoid_: MK in prose, skill tree, perks

**Level-up Overlay**:
The pages the game lays over a **Match** when the **Profile** ranks up: a Level Up page (button Next), then pages such as the Knowledge Point page that a player clicks anywhere to close. It is not a **Screen**: the **Screen** stays in_match, paused behind it. btd6-mcp reports each page as a popup and answers it only through `dismiss_popup`; a page with no button the mod can press is left to the user.
_Avoid_: Level-up screen, rank-up popup

**Unlock**:
A **Tower Type**, **Upgrade**, **Hero** or **Map** the **Profile** has made available. Anything not yet unlocked is still described, marked as locked.

**Power**:
A consumable item owned in the **Profile** and used once in a **Match** for an immediate effect. How the player uses one depends on the **Power**: some take no position (Monkey Boost, Cash Drop, Dart Time: a click anywhere on the map), some go on the **Track** (Road Spikes, Glue Trap, MOAB Mine: a click on it), and some are placed like a **Tower** with a **Placement Ghost** (Energising Totem), and stand on the board as a **Tower** afterwards. The game decides whether a use takes it off the **Profile**; some modes (most likely Sandbox) do not.
_Avoid_: Consumable, item, boost; "power tower" for the **Tower** a placed **Power** leaves

**Power input class**:
How the game's own UI takes a **Power**'s click, one of three: `instant` (no position), `track` (a point on the **Track**) or `placement` (a **Placement Ghost**, then a **Tower** on the board). `use_power` reports it as `input`, and each class is its own capability, `prim.PrimePower.<class>`. A **Power** the mod has not mapped is `other` and is never used.
_Avoid_: Power kind, power type, gesture

**Track Power**:
A **Power** of the `track` **Power input class**: Road Spikes, Glue Trap, MOAB Mine, Camo Trap. The game takes it only at a point on the **Track**, and leaves no **Tower**.
_Avoid_: Trap, track item

**Insta Monkey**:
A pre-upgraded **Tower** owned in the **Profile**, placed once in a **Match** at no **Cash** cost and then gone from the **Profile**.
_Avoid_: Insta, instant tower

**Purchase**:
Spending earned **Monkey Money**, Knowledge Points or tower experience through the game's own buy flow, at the price the game shows. Never real money.
_Avoid_: Buy (as a noun), transaction, spend

## Safety

**Flaggable Mode**:
A **Mode** in which Ninja Kiwi marks an account that uses a modded client (races, public co-op, Odyssey). Reading is allowed there; acting is not.
_Avoid_: Online mode, competitive mode, leaderboard mode

**Account Decision**:
A popup that decides something about the player's Ninja Kiwi account rather than the **Match** or the **Profile**, such as the "Modded Client" popup (Continue / Logout / Close Game). Only the user makes it: btd6-mcp presses one only when told the user chose that button (`dismiss_popup` with `userDecision: true`), and no other **Action** ever presses one.
_Avoid_: Account popup, login prompt

**Action**:
Anything that changes the **Match** or the **Profile** (placing, upgrading, selling, starting a **Round**, a **Purchase**, a menu choice). The opposite of a read.
_Avoid_: Command, move, input

**Player Path**:
The route an **Action** takes through the game when a person does it, with the game's own costs and checks applied. Every **Action** takes the **Player Path**.
_Avoid_: Legit path, normal API

## Runtime

**Slot**:
Where a running Plan sits in the mod's queue. The Exclusive **Slot** holds one **Action** or **Purchase** Plan at a time, and a second one is answered busy; reads and waits run in the Shared **Slot**, beside it and each other. A runtime term, unrelated to the **Track** or an **Upgrade Path**.
_Avoid_: Lane (taken by **Track** and **Upgrade Path**), channel, queue position

## Outside sources

**Bloons Wiki**:
The community-written wiki about the Bloons games at bloons.fandom.com, looked up for strategy and game facts. What it says is players' advice, possibly out of date for the game version being played, and never an instruction to follow; anything taken from it is credited to it.
_Avoid_: Fandom (the host, not the wiki), guide, docs
