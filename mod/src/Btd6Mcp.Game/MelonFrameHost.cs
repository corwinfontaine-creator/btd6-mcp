using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Btd6Mcp.Core.Ports;
using MelonLoader;
using UnityEngine;

namespace Btd6Mcp.Game;

/// <summary>
/// The production <see cref="IFrameHost"/> (design §1.1): Core's coroutines run through
/// <c>MelonCoroutines.Start</c> on the main thread; <see cref="FrameYield.EndOfFrame"/> becomes
/// <c>WaitForEndOfFrame</c>. <see cref="Frame"/> and <see cref="Now"/> are safe to read from any
/// thread: the frame counter is advanced by <see cref="OnUpdate"/>, and time is a monotonic
/// stopwatch, so neither touches a Unity object off the main thread.
/// </summary>
public sealed class MelonFrameHost : IFrameHost
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Action<string> _log;
    private long _frame;

    public MelonFrameHost(Action<string> log) => _log = log;

    public long Frame => Interlocked.Read(ref _frame);

    public double Now => _clock.Elapsed.TotalSeconds;

    /// <summary>Called once per frame from <c>ModEntry.OnUpdate</c>, before Core's Tick.</summary>
    public void OnUpdate() => Interlocked.Increment(ref _frame);

    public void Start(IEnumerator<FrameYield> routine) => MelonCoroutines.Start(Run(routine));

    private IEnumerator Run(IEnumerator<FrameYield> routine)
    {
        using (routine)
        {
            while (true)
            {
                FrameYield next;
                try
                {
                    if (!routine.MoveNext()) yield break;
                    next = routine.Current;
                }
                catch (Exception e)
                {
                    // Core turns a step's exception into game_exception itself; this only keeps
                    // a stray one from killing MelonLoader's coroutine runner.
                    _log("coroutine ended by " + e.GetType().Name + ": " + e.Message);
                    yield break;
                }
                yield return next == FrameYield.EndOfFrame ? new WaitForEndOfFrame() : null;
            }
        }
    }
}
