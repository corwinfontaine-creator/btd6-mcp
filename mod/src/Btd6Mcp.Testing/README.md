# Btd6Mcp.Testing

Test adapters for Core's ports (design §1.1), used by `Btd6Mcp.Core.Tests` and `Btd6Mcp.FakeHost`:

- `FakeWorld : IGameWorld` and its `WorldSpec`: Screens, popups (including Ninja Kiwi's "Modded Client"), Cash, Lives, Rounds that advance on frame ticks, Towers and prices, scripted refusals, late or missing callbacks and exceptions, a Flaggable switch, a Purchase shelf, degraded capabilities.
- `ManualFrames : IFrameHost`: frames move only on `Step`; 60 frames are one second.
- `CoreRig`: Core composed over both, stepping frames only while the Dispatcher needs them.
- `HostRig`: the same behind the real Endpoint on a loopback port with a pump thread (the Endpoint suite, FakeHost).
- `Scenarios` (loader and runner for `protocol/scenarios/*.json`) and `Cassettes` (recorder for `protocol/cassettes/*.jsonl`).

Fakes behave like the real game as documented in `docs/research/07-prototype-findings.md`: callbacks arrive frames later, rounds are 0-based inside the fake and 1-based in DTOs, a placement on the Track is refused and charges nothing. Fixtures are hand-made, never game data (ADR 0006).
