using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Events;
using Btd6Mcp.Core.Plans;
using Btd6Mcp.Core.Ports;

namespace Btd6Mcp.Core.Runtime;

/// <summary>How a Plan ended: a result or an error.</summary>
public sealed record PlanOutcome(JsonNode? Result, ErrorBody? Error);

/// <summary>One submitted Plan. Thread-safe to read from any thread.</summary>
public sealed class Ticket
{
    private readonly TaskCompletionSource<Envelope> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile string? _cancelReason;
    private JsonNode? _progress;

    internal Ticket(string id, BoundPlan plan, double deadlineAt)
    {
        Id = id;
        Plan = plan;
        DeadlineAt = deadlineAt;
    }

    public string Id { get; }
    public BoundPlan Plan { get; }
    public string PlanName => Plan.Spec.Name;
    /// <summary>Host time after which the Plan fails wait_timeout. Starts counting once the preamble settles.</summary>
    public double DeadlineAt { get; internal set; }

    /// <summary>The final envelope, built on the main thread in the frame the Plan ended.</summary>
    public Task<Envelope> Done => _done.Task;
    public bool IsDone => _done.Task.IsCompleted;
    public double? CompletedAt { get; internal set; }

    /// <summary>Journal sequence when submitted; only later Match changes cancel it.</summary>
    public long StartSeq { get; internal set; }

    public JsonNode? Progress
    {
        get { lock (_done) return _progress is null ? null : JsonNode.Parse(_progress.ToJsonString()); }
        internal set { lock (_done) _progress = value; }
    }

    public string? CancelReason => _cancelReason;
    internal void RequestCancel(string reason) => _cancelReason ??= reason;
    internal void Complete(Envelope e) => _done.TrySetResult(e);
}

/// <summary>
/// The main-thread side of the bridge (ADR 0003). Any thread may enqueue jobs, submit Plans,
/// await and cancel; <see cref="Tick"/> runs on the main thread (OnUpdate) and drains jobs within a
/// per-frame budget. Each Plan runs as one coroutine started from inside a job through
/// <see cref="IFrameHost.Start"/>.
/// Slots: one Exclusive Action or Purchase Plan at a time; Reads and Waits run in the Shared Slot.
/// Tickets are kept 60 s after they end, then forgotten.
/// </summary>
public sealed class PlanRunner
{
    public const double RetentionSec = 60;

    /// <summary>Time the preamble may take (the settle wait) before the Plan's own clock starts.</summary>
    public const double PreambleAllowanceSec = 11;

    private readonly ConcurrentQueue<Action> _jobs = new();
    private readonly ConcurrentDictionary<string, Ticket> _tickets = new();
    private readonly object _slotGate = new();
    private readonly IFrameHost _host;
    private readonly Journal _journal;
    private Ticket? _exclusive;
    private int _nextTicket;
    private long _journalSeen;

    public PlanRunner(IFrameHost host, Journal journal)
    {
        _host = host;
        _journal = journal;
        _journalSeen = journal.Seq;
    }

    public int QueuedJobs => _jobs.Count;

    /// <summary>Runs <paramref name="job"/> on the main thread at the next Tick.</summary>
    public Task<T> OnMain<T>(Func<T> job)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _jobs.Enqueue(() =>
        {
            try { tcs.TrySetResult(job()); }
            catch (Exception e) { tcs.TrySetException(e); }
        });
        return tcs.Task;
    }

    /// <summary>
    /// Reserves a Slot and creates a ticket. Returns null with <paramref name="busyWith"/> set when
    /// an Exclusive Plan is already running and this one needs the Exclusive Slot.
    /// </summary>
    public Ticket? Submit(BoundPlan plan, out Ticket? busyWith)
    {
        busyWith = null;
        var id = "t" + Interlocked.Increment(ref _nextTicket).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var ticket = new Ticket(id, plan, _host.Now + plan.DeadlineSec + PreambleAllowanceSec) { StartSeq = _journal.Seq };
        if (plan.Spec.Slot == Slot.Exclusive)
        {
            lock (_slotGate)
            {
                if (_exclusive is { IsDone: false }) { busyWith = _exclusive; return null; }
                _exclusive = ticket;
            }
        }
        _tickets[id] = ticket;
        return ticket;
    }

    public Ticket? Find(string id) => _tickets.TryGetValue(id, out var t) ? t : null;

    /// <summary>Asks the Plan to stop at its next step. Any thread.</summary>
    public bool Cancel(string ticketId, string reason = CancelReasons.Client)
    {
        if (!_tickets.TryGetValue(ticketId, out var t)) return false;
        t.RequestCancel(reason);
        return true;
    }

    /// <summary>
    /// Main thread, inside a job: starts the Plan's coroutine. <paramref name="finish"/> builds the
    /// final envelope in the frame the Plan ends.
    /// </summary>
    public void Start(Ticket ticket, IEnumerable<Step> steps, PlanContext ctx, IGameWorld rawWorld,
        Func<PlanOutcome, Envelope> finish)
    {
        _host.Start(Drive(ticket, steps, ctx, rawWorld, finish));
    }

    /// <summary>Ends a ticket that never started (refused before its coroutine). Main thread.</summary>
    public void CompleteUnstarted(Ticket ticket, Envelope envelope) => Finish(ticket, envelope);

    private IEnumerator<FrameYield> Drive(Ticket t, IEnumerable<Step> body, PlanContext ctx, IGameWorld raw,
        Func<PlanOutcome, Envelope> finish)
    {
        IEnumerator<Step> steps;
        try { steps = body.GetEnumerator(); }
        catch (Exception e) { Finish(t, finish(Exception(e))); yield break; }

        while (true)
        {
            if (t.CancelReason is { } reason)
            {
                ClosePrime(ctx, raw);
                Finish(t, finish(new PlanOutcome(null, new ErrorBody(ErrorCodes.Cancelled, $"Cancelled: {reason}.", false,
                    new JsonObject { ["reason"] = reason }))));
                yield break;
            }
            if (_host.Now > t.DeadlineAt)
            {
                ClosePrime(ctx, raw);
                Finish(t, finish(new PlanOutcome(null, Timeout(raw, t.Plan.DeadlineSec))));
                yield break;
            }

            bool has;
            Step? step = null;
            PlanOutcome? end = null;
            try
            {
                has = steps.MoveNext();
                if (has) step = steps.Current;
            }
            catch (PlanFailedException f) { has = false; end = new PlanOutcome(null, f.Error); }
            catch (Exception e) { has = false; end = Exception(e); }

            if (!has)
            {
                ClosePrime(ctx, raw);
                Finish(t, finish(end ?? new PlanOutcome(new JsonObject(), null)));
                yield break;
            }

            switch (step)
            {
                case Step.Frames f:
                    for (var i = 0; i < Math.Max(1, f.N); i++)
                    {
                        yield return FrameYield.NextFrame;
                        if (t.CancelReason is not null || _host.Now > t.DeadlineAt) break;
                    }
                    break;
                case Step.EndOfFrame:
                    yield return FrameYield.EndOfFrame;
                    break;
                case Step.StartClock:
                    t.DeadlineAt = _host.Now + t.Plan.DeadlineSec;
                    break;
                case Step.Progress p:
                    t.Progress = p.Value;
                    break;
                case Step.Done d:
                    ClosePrime(ctx, raw);
                    Finish(t, finish(new PlanOutcome(d.Result ?? new JsonObject(), null)));
                    yield break;
                case Step.Fail fail:
                    ClosePrime(ctx, raw);
                    Finish(t, finish(new PlanOutcome(null, fail.Error)));
                    yield break;
            }
        }
    }

    private PlanOutcome Exception(Exception e) => new(null, new ErrorBody(ErrorCodes.GameException,
        $"{e.GetType().Name}: {e.Message}", false,
        new JsonObject { ["type"] = e.GetType().Name, ["frame"] = _host.Frame }));

    private static ErrorBody Timeout(IGameWorld raw, double sec)
    {
        BoardView? b = null;
        try { b = raw.Observe(new LensSet(new[] { Lenses.Board })).Board; } catch { /* reported without the board */ }
        return new ErrorBody(ErrorCodes.WaitTimeout,
            $"The Plan's deadline ({sec:0.#} s) passed. The game is as it was; calling again resumes.", true,
            new JsonObject { ["round"] = b?.Round, ["lives"] = b?.Lives, ["cash"] = b?.Cash });
    }

    private static void ClosePrime(PlanContext ctx, IGameWorld raw)
    {
        if (!ctx.PrimeOpen) return;
        try { raw.Actuate(new Primitive.CancelPrime()); } catch { /* best effort */ }
        ctx.PrimeClosed();
    }

    private void Finish(Ticket t, Envelope e)
    {
        t.CompletedAt = _host.Now;
        lock (_slotGate) if (ReferenceEquals(_exclusive, t)) _exclusive = null;
        t.Complete(e);
    }

    /// <summary>Main thread, once per frame: drain jobs within the budget, cancel on Match changes, forget old tickets.</summary>
    public void Tick(TimeSpan budget)
    {
        var sw = Stopwatch.StartNew();
        while (_jobs.TryDequeue(out var job))
        {
            job();
            if (sw.Elapsed >= budget) break;
        }

        foreach (var e in _journal.Since(_journalSeen))
        {
            _journalSeen = e.Seq;
            var reason = e.Kind switch
            {
                GameEvents.MatchRestarted => CancelReasons.MatchRestarted,
                GameEvents.MatchQuit => CancelReasons.MatchQuit,
                _ => null,
            };
            if (reason is null) continue;
            foreach (var t in _tickets.Values.Where(t => !t.IsDone && !t.Plan.Spec.SurvivesMatchChange && t.StartSeq < e.Seq))
                t.RequestCancel(reason);
        }

        var now = _host.Now;
        foreach (var kv in _tickets)
            if (kv.Value.CompletedAt is { } at && now - at > RetentionSec)
                _tickets.TryRemove(kv.Key, out _);
    }
}
