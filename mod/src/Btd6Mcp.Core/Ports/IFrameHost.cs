using System.Collections.Generic;

namespace Btd6Mcp.Core.Ports;

/// <summary>
/// The frame clock and coroutine runner (design §1.1). Production: MelonFrameHost
/// (MelonCoroutines.Start). Tests: ManualFrames, stepped by the test.
/// </summary>
public interface IFrameHost
{
    /// <summary>Run a coroutine on the main thread, one step per yield.</summary>
    void Start(IEnumerator<FrameYield> routine);

    /// <summary>Frames since start; increases by one per frame.</summary>
    long Frame { get; }

    /// <summary>Seconds since start, monotonic.</summary>
    double Now { get; }
}

/// <summary>What a coroutine waits for before its next step.</summary>
public enum FrameYield
{
    /// <summary>Resume next frame.</summary>
    NextFrame,

    /// <summary>Resume at the end of this frame (WaitForEndOfFrame), for screenshots.</summary>
    EndOfFrame,
}
