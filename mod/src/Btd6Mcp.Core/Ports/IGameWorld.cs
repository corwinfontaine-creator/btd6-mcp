using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Ports;

/// <summary>
/// The game seam (design §1.1). Production: GameWorld (IL2CPP) wrapped in GatedWorld.
/// Tests and FakeHost: FakeWorld.
///
/// Invariants: main thread only; nothing returned or kept is an IL2CPP or Unity type; objects are
/// looked up again by Tower Id on every call (ADR 0003).
/// </summary>
public interface IGameWorld
{
    /// <summary>Read the requested lenses in one frame. <c>screen</c> is always filled.</summary>
    Observation Observe(LensSet lenses);

    /// <summary>
    /// Issue one Player Path input. Never blocks: the game's callback arrives frames later and
    /// settles the receipt in a later <see cref="Observation.Receipts"/>.
    /// </summary>
    Receipt Actuate(Primitive primitive);

    /// <summary>Which lenses and primitives work in this game build.</summary>
    Capabilities Probe();
}
