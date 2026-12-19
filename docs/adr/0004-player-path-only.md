# Every action goes through the game's own player path; nothing writes the profile

Placing, upgrading, using powers and instas, and purchases all call what the game's own UI calls, with placement and cost checks on and no cost overrides. Nothing writes monkey money, knowledge, unlocks, experience or owned items, and nothing calls a save directly. The user's rule is that Claude may do anything a player can do but must not modify progression. Mod Helper and the game expose many shortcuts (`AddCash`, `SetRound`, `ignorePlacementChecks`, `powerManager.Activate`, `ContinueFromCheckpoint` with a cost argument), and they are banned even where they would make the code simpler.

## Consequences

Powers, instas and Geraldo items are placed through the game's own input modes (prime, then commit at a position), because that is the only path where the game consumes the owned item itself. Purchases press the game's own buy buttons rather than calling a method that takes a price.
