# btd6-mcp

Let Claude (or any MCP client) see and play **Bloons TD 6**. It can place and upgrade towers, run rounds, use heroes, powers and abilities, start games from the menu, and read your account. Or it can sit beside you and coach.

It has two parts:

- **A mod** (C#, MelonLoader + BTD6 Mod Helper) that runs inside the game. It serves a small HTTP API on `127.0.0.1` that only local programs holding its token can use.
- **An MCP server** (TypeScript) that turns that API into 32 tools, such as `place_tower`, `upgrade_tower`, `play_round` and `screenshot`, plus `search_wiki` and `read_wiki` for community strategy from the Bloons Wiki.

Not affiliated with or endorsed by Ninja Kiwi. Bloons TD 6 is their game. This repo contains no game files, game data or decompiled code.

> [!WARNING]
> **Your account can be flagged.** Ninja Kiwi tolerates modded clients only in private single-player and private co-op. Their Terms of Service forbid "autoplay, bot" without written consent, and an AI player plausibly counts. A flagged account is kept out of leaderboards and matched only with other flagged players. **Use a separate account for modding**, or ask Ninja Kiwi support for consent.
>
> btd6-mcp tries not to make things worse. It refuses every Action in races, public co-op and Odyssey, where merely running a mod gets an account flagged; reading still works there. It never writes Monkey Money, unlocks, experience or owned items directly. Purchases spend them only through the game's own buy buttons, at the price the game shows, after you confirm a quote. Purchases currently answer `unsupported` until the shop buttons are verified on a live game. Everything else it does goes through the game's own controls, at the game's own prices. It never presses Ninja Kiwi's "Modded Client" popup for you.

## Setup (Windows)

You need Bloons TD 6 on Steam, [Git for Windows](https://git-scm.com/download/win) and [Node.js](https://nodejs.org) 20.9 or newer. Then, in Git Bash:

```bash
git clone https://github.com/corwinfontaine-creator/btd6-mcp
cd btd6-mcp
bash scripts/setup-wizard.sh
```

The wizard walks you through the following, checking each download against the SHA-256 GitHub publishes:
1. Installs the .NET 6 runtime that MelonLoader needs. This shows an admin prompt.
2. Installs MelonLoader 0.7.3, BTD6 Mod Helper 3.6.15 and the btd6-mcp mod.
3. Checks that Microsoft Defender didn't quarantine the loader.
4. Launches the game once.
5. Confirms the mod answers.
6. Registers the server with Claude Code and prints the Claude Desktop config.

To install by hand, follow the wizard's stages in [scripts/setup-wizard.sh](scripts/setup-wizard.sh); each one is a few lines. Two traps found on a real install:
- **Defender quarantined MelonLoader 0.7.4's `winhttp.dll`** as a false positive. Use 0.7.3, whose loader is `version.dll`.
- **Without .NET 6 the first modded launch hangs** silently.

Uninstall: delete `version.dll`, `MelonLoader/`, `Mods/` and `UserData/btd6-mcp/` from the game folder. Or verify the game files in Steam.

## Using it

Start the game and get to the main menu. Then talk to Claude:

- "Start Monkey Meadow on Hard, CHIMPS, and play it."
- "Watch my game and tell me what to upgrade next."
- "What's in my monkey knowledge tree, and what should I buy with my 4 points?"

Every reply during a match is a **Turn Report**: cash, lives, round, and what changed since the last one. Purchases always take two calls. The first returns a quote with the price; the second, with `confirm: true`, buys it. Set `BTD6_MCP_CONFIRM_PURCHASES=1` to have your MCP client ask you before every purchase.

| Group | Tools |
|---|---|
| Looking | `get_status`, `get_match`, `get_tower`, `list_tower_types`, `check_placement`, `get_map`, `screenshot`, `get_profile`, `get_current_events`, `search_wiki`, `read_wiki` |
| Playing | `place_tower`, `upgrade_tower`, `sell_tower`, `set_targeting`, `use_ability`, `use_hero_panel`, `use_power`, `place_insta_monkey`, `play_round`, `start_round`, `wait_for`, `set_speed` |
| Menus and purchases | `start_match`, `continue_save`, `choose_hero`, `restart_match`, `quit_to_menu`, `enter_freeplay`, `continue_after_defeat`, `purchase`, `dismiss_popup` |

Positions are game world coordinates, which don't depend on window size. `screenshot` draws them as a labelled grid.

## How it works

```
Claude ─MCP stdio─▶ server/ (TypeScript) ─HTTP 127.0.0.1:7643─▶ Btd6Mcp.dll inside BTD6
                    tools, Turn Reports,     token from              Plans on the Unity main thread,
                    screenshot grid          UserData/btd6-mcp/      one gate for flaggable modes
```

- The vocabulary is in [GLOSSARY.md](GLOSSARY.md).
- The design (protocol, Plans, tool surface, test strategy) is in [docs/design/README.md](docs/design/README.md).
- The decisions behind it are in [docs/adr/](docs/adr/).
- What was verified in the real game is in [docs/research/07-prototype-findings.md](docs/research/07-prototype-findings.md).

## Developing

See [CLAUDE.md](CLAUDE.md), the contributor guide for people and coding agents alike. In short:
- **Server:** `pnpm test`, `pnpm test:e2e` and `pnpm build` in `server/`.
- **Mod core:** `dotnet test mod/tests/Btd6Mcp.Core.Tests`.
- **Live check:** `pnpm conformance:live` against a running game.

The game-facing project only builds next to a BTD6 install with MelonLoader, so CI builds and tests everything else.

## License

- The mod (`mod/`) is **GPL-3.0**, because it builds on BTD6 Mod Helper (GPL-3.0). See [mod/LICENSE](mod/LICENSE).
- The MCP server (`server/`) is **MIT**. See [server/LICENSE](server/LICENSE).
- The documentation and protocol files are MIT.
