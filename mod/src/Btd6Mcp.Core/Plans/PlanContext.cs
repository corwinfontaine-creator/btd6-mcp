using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Events;
using Btd6Mcp.Core.Helpers;
using Btd6Mcp.Core.Ports;
using Btd6Mcp.Core.Purchases;

namespace Btd6Mcp.Core.Plans;

/// <summary>
/// What a running Plan sees. Observe and Actuate run in the current frame on the main thread;
/// the world is the GatedWorld, so every action primitive is gated again.
/// </summary>
public sealed class PlanContext
{
    public PlanContext(PlanSpec spec, IGameWorld world, Journal journal, PurchaseDesk desk, IFrameHost host,
        bool? confirm, string? quoteId)
    {
        Spec = spec;
        World = world;
        Journal = journal;
        Desk = desk;
        Host = host;
        Confirm = confirm;
        QuoteId = quoteId;
        StartSeq = journal.Seq;
    }

    public PlanSpec Spec { get; }
    public IGameWorld World { get; }
    public Journal Journal { get; }
    public PurchaseDesk Desk { get; }
    public IFrameHost Host { get; }
    public bool? Confirm { get; }
    public string? QuoteId { get; }

    /// <summary>Journal sequence when the Plan was submitted.</summary>
    public long StartSeq { get; }

    /// <summary>Set while the Plan itself expects a popup (a Purchase confirmation).</summary>
    public bool ExpectPopup { get; set; }

    /// <summary>A Prime is open; the runner sends CancelPrime if the Plan ends with it open.</summary>
    public bool PrimeOpen { get; private set; }

    public Observation Observe(params string[] lenses) => Observe(new LensSet(lenses));

    /// <summary>
    /// Reads lenses. Fails <c>unexpected_popup</c> when a popup the Plan did not expect is open, and
    /// <c>wrong_screen</c> when the Plan must stay on its Screen and the Screen moved.
    /// </summary>
    public Observation Observe(LensSet lenses)
    {
        var obs = TierFiveRule.Observe(World, lenses);
        var screen = obs.Screen;
        if (screen.Popup is not null && !ExpectPopup && !Spec.AllowsPopup)
            throw Errors.UnexpectedPopup(screen.Popup);
        if (Spec.StayOnRequiredScreen && Spec.RequiredScreens is { } req && !req.Contains(screen.Id))
            throw Errors.WrongScreen(req, screen.Id, ScreenRoutes.SuggestFor(Spec, screen.Id));
        return obs;
    }

    /// <summary>
    /// Fails <c>unsupported</c> when Probe reports <paramref name="capability"/> degraded. For needs
    /// that depend on the arguments (which shop, which menu), checked before anything is actuated.
    /// </summary>
    public void Require(string capability)
    {
        var caps = World.Probe();
        if (!caps.IsOk(capability)) throw new PlanFailedException(Errors.Unsupported(capability, caps));
    }

    public Receipt Actuate(Primitive p)
    {
        var r = World.Actuate(p);
        if (p is Primitive.Prime or Primitive.PrimeAbility && r.Status != ReceiptStatus.Rejected) PrimeOpen = true;
        if (p is Primitive.CancelPrime || (p is Primitive.Commit && r.Status == ReceiptStatus.Accepted)) PrimeOpen = false;
        return r;
    }

    /// <summary>Marks a prime closed once a Commit's receipt settles as accepted.</summary>
    public void PrimeClosed() => PrimeOpen = false;

    /// <summary>
    /// Waits until the receipt settles (accepted or rejected), up to <paramref name="maxFrames"/>.
    /// The game's own callbacks arrive frames later. Fails <c>wait_timeout</c> when none came.
    /// </summary>
    public IEnumerable<Step> WaitReceipt(Receipt first, Ref<Receipt> into, int maxFrames = 30)
    {
        var r = first;
        var frames = 0;
        while (r.Status == ReceiptStatus.Pending)
        {
            if (frames >= maxFrames)
            {
                var o = World.Observe(new LensSet(new[] { Lenses.Screen, Lenses.Board }));
                var b = o.Board;
                var details = new JsonObject
                {
                    ["round"] = b?.Round, ["lives"] = b?.Lives, ["cash"] = b?.Cash, ["receipt"] = r.Id,
                };
                throw new PlanFailedException(ErrorCodes.WaitTimeout,
                    $"The game did not answer within {maxFrames} frames." + PopupOver(o.Screen.Popup, details),
                    details, retryable: true);
            }
            yield return Step.NextFrame;
            frames++;
            var obs = Observe(new LensSet(new[] { Lenses.Screen }, Receipts: new[] { first.Id }));
            if (obs.Receipts is not null && obs.Receipts.TryGetValue(first.Id, out var now)) r = now;
        }
        into.Value = r;
    }

    /// <summary>Waits until <paramref name="until"/> holds, observing once per frame, up to maxFrames.</summary>
    /// <remarks>
    /// <paramref name="pressed"/> names the popup button this Plan just pressed: a timeout with that
    /// popup still open then says the press did not close it, so the caller asks the user rather
    /// than pressing it again.
    /// </remarks>
    public IEnumerable<Step> WaitFor(LensSet lenses, Func<Observation, bool> until, Ref<Observation> into, int maxFrames, string what, string? pressed = null)
    {
        for (var i = 0; ; i++)
        {
            var obs = Observe(lenses);
            if (until(obs)) { into.Value = obs; yield break; }
            if (i >= maxFrames)
            {
                var details = new JsonObject { ["round"] = obs.Board?.Round, ["lives"] = obs.Board?.Lives, ["cash"] = obs.Board?.Cash };
                throw new PlanFailedException(ErrorCodes.WaitTimeout,
                    $"Timed out waiting for {what}." + PopupOver(obs.Screen.Popup, details, pressed), details, retryable: true);
            }
            yield return Step.NextFrame;
        }
    }

    /// <summary>
    /// For a timeout: the popup or full-screen overlay open over the game, which pauses it (live, 58.2:
    /// the Profile level-up overlay stalled every Action), with how it is answered. Adds it to
    /// <paramref name="details"/> as <c>popup</c> (with <c>accountDecision</c> and <c>pressed</c>
    /// when they apply); empty when none is open. It lists every button and never picks one: which
    /// button to press is the caller's choice, or the user's.
    /// </summary>
    private static string PopupOver(PopupView? popup, JsonObject details, string? pressed = null)
    {
        if (popup is null) return "";
        var buttons = new JsonArray();
        foreach (var x in popup.Buttons) buttons.Add(x);
        var view = new JsonObject { ["title"] = popup.Title, ["body"] = popup.Body, ["buttons"] = buttons };
        var accountDecision = UiPaths.IsAccountDecision(popup);
        if (accountDecision) view["accountDecision"] = true;
        if (pressed is not null) view["pressed"] = pressed;
        details["popup"] = view;
        var open = $" \"{popup.Title}\" is open over the game";
        if (pressed is not null) return open + $"; pressing {pressed} did not close it, so ask the user to click through it in the game.";
        if (accountDecision) return open + "; it is a decision about the player's account, so ask the user which button to press.";
        if (popup.Buttons.Count == 0) return open + " and shows no button the mod can press; a player clicks through it in the game.";
        return open + $"; dismiss_popup with one of: {string.Join(", ", popup.Buttons)} answers it.";
    }

    /// <summary>Resolve a name against the live names of one kind (ADR 0006); fails unknown_name.</summary>
    public string ResolveName(string kind, string input)
    {
        var names = Observe(new LensSet(new[] { Lenses.Names }, NamesKind: kind)).Names;
        return ResolveIn(kind, input, names?.Entries ?? Array.Empty<NameEntry>());
    }

    public static string ResolveIn(string kind, string input, IReadOnlyList<NameEntry> entries)
    {
        var r = NameResolver.Resolve(input, entries);
        return r switch
        {
            NameMatch.Exact e => e.Id,
            NameMatch.Unique u => u.Id,
            NameMatch.Ambiguous a => throw Errors.UnknownName(kind, input, a.Ids),
            NameMatch.Unknown u => throw Errors.UnknownName(kind, input, u.Suggestions),
            _ => throw new InvalidOperationException(),
        };
    }

    /// <summary>The Tower with this Tower Id, or unknown_name listing the Tower Ids on the board.</summary>
    public TowerDetailView Tower(int id)
    {
        var obs = Observe(new LensSet(new[] { Lenses.Tower, Lenses.Board }, Tower: id));
        if (obs.Tower is not null) return obs.Tower;
        throw Errors.UnknownName("tower", id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            (obs.Board?.Towers ?? Array.Empty<TowerView>()).Select(t => t.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    public BoardView Board() =>
        Observe(Lenses.Board).Board ?? throw Errors.WrongScreen(new[] { ScreenIds.InMatch }, Observe(Lenses.Screen).Screen.Id, null);
}
