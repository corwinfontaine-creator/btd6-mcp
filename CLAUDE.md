# btd6-mcp: notes for agents working on this repo

A C# MelonLoader mod (`mod/`, GPL-3.0) serves a local HTTP bridge inside Bloons TD 6. A TypeScript MCP server (`server/`, MIT) turns that bridge into tools. Build and test commands live in `server/package.json`, `.github/workflows/ci.yml` and `protocol/README.md`; read them there.

## Before changing behaviour

- **Speak the glossary.** Names in code, tests, tool text and docs come from [GLOSSARY.md](GLOSSARY.md): Match, Tower, Tier, Cash, Profile, Screen, Turn Report and so on. When a new concept appears, add it there first with the domain-modeling discipline.
- **Respect the ADRs** in [docs/adr/](docs/adr/). A change that contradicts one gets a new ADR that replaces it, and the old one is deleted.
- **The design** is [docs/design/README.md](docs/design/README.md): the `IGameWorld` port, Plans, the bridge protocol, the 30 tools.

## The Player Path rule

Every Action goes through what the game's own UI calls, with the game's checks and prices on. That means placement and cost checks on, `costOverride: -1`, `deductCash: true`, the prime-then-commit input modes for Powers and Insta Monkeys, and the game's own buy buttons for Purchases. Profile data is read-only.

A new capability becomes a new primitive in the closed `Primitive` set. Add the cheat calls listed in [docs/research/README.md §5](docs/research/README.md) to `mod/tools/check-banned-calls.sh` whenever a new one turns up. CI runs it over `Btd6Mcp.Game`.

Actions are refused only in Flaggable Modes (`CanGetFlagged()`, ADR 0005). Popups such as Ninja Kiwi's "Modded Client" are reported, and are pressed only when a caller names the button.

## Where tests go

There are six agreed seams, listed in the design's §5. Write a test only at one of them, red before green:

1. Core, through `Dispatcher.Handle` with FakeWorld (`CoreRig`).
2. Endpoint, over loopback. This suite records the cassettes.
3. Server, with an in-memory MCP client and FakeBridge.
4. HttpBridge against FakeHost (`pnpm test:e2e`).
5. Vision (the screenshot grid), with real sharp.
6. Live conformance against the real game.

**Changing the wire** means bumping `ProtocolInfo.Minor` and its TS mirror, then re-recording the cassettes as `protocol/README.md` describes.

**FakeWorld is a belief about the game.** When live conformance disagrees with it, fix the scenario first, then FakeWorld. A test passing only proves the belief.

## Things the environment will not tell you

- **Windows MAX_PATH.** This checkout may sit under a long path. TS 7's native `tsc`, pnpm's nested store and `git show <rev>:<path>` all fail past 260 characters, which is why TypeScript 6 and `nodeLinker: hoisted` are used. When a tool fails on a path, work in a short `git worktree` such as `C:/Users/<you>/wt-x` and fast-forward main.
- **`Btd6Mcp.Game` builds only next to a real install.** It references the interop MelonLoader generates from the player's game (`$(BloonsTD6)`, set in `mod/Directory.Build.props`). CI builds `mod/Btd6Mcp.Ci.slnf`, which leaves Game out. Never commit generated assemblies or anything dumped from the game (ADR 0006).
- **Game facts proven live** are in [docs/research/07-prototype-findings.md](docs/research/07-prototype-findings.md), and they win over older research notes:
  - Rounds are 0-based in the game and 1-based on the wire.
  - A Tower's board y is not Unity's `position.y`.
  - `IsAccountFlagged()` throws before the Profile loads.
  - Leaving the title screen goes through `TitleScreen.OnPlayButtonClicked()`.
- **Checking an interop signature** without decompiling: rebuild the printer from `git cat-file -p prototype/http-spike:prototypes/PROTOTYPE-signature-dump/Program.cs` (plus its csproj) in a temp folder, and keep its output out of the repo.
- **Setup traps on Windows:** Defender quarantined MelonLoader 0.7.4's `winhttp.dll`, so use 0.7.3. MelonLoader needs the .NET 6 runtime. `scripts/setup-wizard.sh` checks both.

## Live conformance (seam 6)

You need a running game with the Release `Btd6Mcp.dll` in `<game>/Mods/` and the game on the main menu, on a profile you can afford to have flagged. Then run `pnpm build && pnpm conformance:live` in `server/`. To explore one tool, run `pnpm conformance:live call <tool> '<json>'`.

The game only loads a new dll when it restarts. Run it before each release and after every game update, then record what it proved in research 07.
