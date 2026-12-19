# Btd6Mcp.Testing

Test adapters for Core's ports (design §1.1): `FakeWorld : IGameWorld`, `ManualFrames : IFrameHost`, the scenario loader for `protocol/scenarios/*.yaml` and the cassette recorder for `protocol/cassettes/*.jsonl`. Used by `Btd6Mcp.Core.Tests` and `Btd6Mcp.FakeHost`.

Fakes behave like the real game as documented in `docs/research/07-prototype-findings.md`: callbacks arrive frames later, rounds are 0-based inside the fake and 1-based in DTOs, a placement on the Track is refused and charges nothing. Fixtures are hand-made, never game data (ADR 0006).
