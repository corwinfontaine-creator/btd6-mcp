# Drive the game from an in-game mod, not the screen

Claude reads and acts through a MelonLoader mod built on BTD6 Mod Helper that runs inside the game, instead of reading pixels and moving the mouse. A mod gets exact state (cash, tiers, ids, prices at the current difficulty) and survives UI changes, window sizes and second monitors, which every screen-driven bot we found breaks on. The cost: users must install MelonLoader and Mod Helper, and the mod has to be rebuilt when a game update renames the classes it uses.

## Considered Options

- **Screen and input automation** (pyautogui and OCR, or the approach of `trqlmao/btd6-bot`, which reads memory and clicks). No install inside the game, but brittle at 2560×1440 and blind to most state.
- **Both.** We keep one screen-shaped piece: the mod returns a screenshot with a world-coordinate grid so Claude can see the map when choosing placements.
