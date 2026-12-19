using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Plans;

/// <summary>
/// The settle rule shared by the Dispatcher's Preamble and the menu Plans: a Screen counts as
/// settled once it has shown no transition and no loading for <see cref="Frames"/> frames in a row
/// (on the expected Screen, where there is one).
/// </summary>
internal sealed class Settle
{
    /// <summary>Consecutive settled frames needed.</summary>
    public const int Frames = 5;

    private int _count;

    /// <summary>No transition and no loading in this frame.</summary>
    public static bool Still(ScreenView s) => !s.Transitioning && !s.Loading;

    /// <summary>On <paramref name="target"/>, with no transition and no loading, in this frame.</summary>
    public static bool StillOn(ScreenView s, string target) => s.Id == target && Still(s);

    /// <summary>Counts one frame; true once <see cref="Frames"/> settled frames have run in a row.</summary>
    public bool Count(bool settledThisFrame)
    {
        _count = settledThisFrame ? _count + 1 : 0;
        return _count >= Frames;
    }
}
