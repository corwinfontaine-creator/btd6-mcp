using BTD_Mod_Helper;
using MelonLoader;

[assembly: MelonInfo(typeof(Btd6Mcp.Game.ModEntry), "btd6-mcp", "0.1.0", "btd6-mcp contributors")]
[assembly: MelonGame("Ninja Kiwi", "BloonsTD6")]

namespace Btd6Mcp.Game;

/// <summary>
/// The composition root (design §1.1). Skeleton only: it will build Core with
/// GatedWorld(new GameWorld()), start the Endpoint, and call runner.Tick(4 ms) from OnUpdate.
/// </summary>
public sealed class ModEntry : BloonsTD6Mod
{
}
