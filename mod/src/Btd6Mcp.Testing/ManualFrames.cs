using System;
using System.Collections.Generic;
using Btd6Mcp.Core.Ports;

namespace Btd6Mcp.Testing;

/// <summary>
/// The test frame host: time moves only when the test calls <see cref="Step"/>. Behaves like
/// Unity's coroutines as MelonCoroutines uses them: <see cref="Start"/> runs the first step at
/// once; <c>NextFrame</c> resumes in the next frame after the Update handlers; <c>EndOfFrame</c>
/// resumes at the end of the current frame. 60 frames are one second of <see cref="Now"/>.
/// Single-threaded: only one thread may call Step (the test, or a pump thread standing in for OnUpdate).
/// </summary>
public sealed class ManualFrames : IFrameHost
{
    public const double Fps = 60;

    private sealed class Routine
    {
        public Routine(IEnumerator<FrameYield> e) => E = e;
        public IEnumerator<FrameYield> E { get; }
        public FrameYield Wait { get; set; }
        public long Since { get; set; }
    }

    private readonly List<Routine> _routines = new();
    private readonly List<Action> _update = new();

    public long Frame { get; private set; }
    public double Now => Frame / Fps;

    /// <summary>Running coroutines.</summary>
    public int Running => _routines.Count;

    /// <summary>Called once per frame, before coroutines resume (the game's Update, then the mod's OnUpdate).</summary>
    public void OnUpdate(Action handler) => _update.Add(handler);

    public void Start(IEnumerator<FrameYield> routine)
    {
        var r = new Routine(routine);
        if (Advance(r)) _routines.Add(r);
    }

    public void Step(int frames = 1)
    {
        for (var i = 0; i < frames; i++)
        {
            Frame++;
            var due = _routines.FindAll(r => r.Wait == FrameYield.NextFrame && r.Since < Frame);
            foreach (var h in _update) h();
            foreach (var r in due) if (!Advance(r)) _routines.Remove(r);
            var endOfFrame = _routines.FindAll(r => r.Wait == FrameYield.EndOfFrame);
            foreach (var r in endOfFrame) if (!Advance(r)) _routines.Remove(r);
        }
    }

    private bool Advance(Routine r)
    {
        if (!r.E.MoveNext()) return false;
        r.Wait = r.E.Current;
        r.Since = Frame;
        return true;
    }
}
