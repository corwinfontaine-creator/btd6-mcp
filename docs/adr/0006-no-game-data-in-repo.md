# No game data in the repository; everything is read from the running game

Tower, upgrade, map, price, power and Geraldo tables come from the live `GameModel` at runtime. The repo contains no dumps, no generated interop assemblies and no decompiled code. Game content is Ninja Kiwi's property, and every public dataset we found (Mod Helper's export, the wikis, cyberquincy) is unlicensed, AGPL or share-alike. Tests use small hand-made fixtures that only mimic the shape of the data. CI builds the mod against `doombubbles/btd6-ci-dependencies` stubs rather than committed assemblies.
