using System;
using System.Collections.Generic;
using System.Linq;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Helpers;
using Btd6Mcp.Core.Ports;

namespace Btd6Mcp.Game.World;

/// <summary>
/// The production <see cref="IGameWorld"/> (design §1.1): the only code that reads or drives
/// the game. Each lens and primitive family lives in its own file under Lenses/ and Primitives/
/// as a part of this class, and declares the interop members it needs for <see cref="Probe"/>.
///
/// Everything follows the Player Path (ADR 0004): checks on, no cost override, the game's own
/// prime-then-commit input modes, the game's own buttons for Purchases. Nothing writes the
/// Profile. Main thread only; nothing returned or kept is an IL2CPP or Unity type.
/// </summary>
public sealed partial class GameWorld : IGameWorld
{
    private readonly ReceiptBook _receipts = new();
    private readonly Func<long> _frame;
    private readonly Action<string> _log;
    private Capabilities _capabilities = new(new Dictionary<string, CapabilityStatus>());
    private int _matchNumber;

    /// <param name="frame">The current frame number (from the frame host).</param>
    /// <param name="log">Where diagnostics go (MelonLogger in production).</param>
    public GameWorld(Func<long> frame, Action<string> log)
    {
        _frame = frame;
        _log = log;
        Reprobe();
    }

    private long Frame => _frame();

    // ---------------------------------------------------------------- IGameWorld

    public Observation Observe(LensSet lenses)
    {
        var o = new Observation(ReadScreen());
        foreach (var lens in lenses.Lenses.Distinct())
        {
            if (lens == Lenses.Screen) continue;
            if (!_capabilities.IsOk(ProbeRunner.Lens(lens))) continue;
            o = lens switch
            {
                Lenses.Match => o with { Match = ReadMatch(o.Screen) },
                Lenses.Board => o with { Board = ReadBoard() },
                Lenses.Tower => o with { Tower = lenses.Tower is int id ? ReadTower(id) : null },
                Lenses.TowerTypes => o with { TowerTypes = ReadTowerTypes() },
                Lenses.Placement => o with { Placement = lenses.Placement is { } q ? ReadPlacement(q) : null },
                Lenses.Map => o with { Map = ReadMap() },
                Lenses.Hero => o with { Hero = ReadHero(withPanel: true) },
                Lenses.Inventory => o with { Inventory = ReadInventory() },
                Lenses.Profile => o with { Profile = ReadProfile() },
                Lenses.Names => o with { Names = ReadNames(lenses.NamesKind ?? NameKinds.TowerType) },
                Lenses.Ui => o with { Ui = ReadUi(lenses.UiPath) },
                _ => o,
            };
        }
        return o with { Receipts = _receipts.Read(lenses.Receipts, Frame) };
    }

    public Receipt Actuate(Primitive primitive)
    {
        var capability = CapabilityOf(primitive);
        if (capability != null && !_capabilities.IsOk(capability))
        {
            _capabilities.Entries.TryGetValue(capability, out var status);
            return _receipts.Rejected(Frame, RejectionReasons.Other, "unsupported: " + status?.DegradedReason);
        }

        try
        {
            return primitive switch
            {
                Primitive.Place p => Place(p),
                Primitive.Upgrade p => Upgrade(p),
                Primitive.UpgradeParagon p => UpgradeParagon(p),
                Primitive.Sell p => Sell(p),
                Primitive.SetTargeting p => SetTargeting(p),
                Primitive.SetTargetPoint p => SetTargetPoint(p),
                Primitive.ActivateAbility p => ActivateAbility(p),
                Primitive.PrimeAbility p => PrimeAbility(p),
                Primitive.PanelControl p => PanelControl(p),
                Primitive.Prime p => Prime(p),
                Primitive.Commit p => Commit(p),
                Primitive.CancelPrime => CancelPrime(),
                Primitive.StartRound => StartRound(),
                Primitive.SetFastForward p => SetFastForward(p),
                Primitive.SetAutoStart p => SetAutoStart(p),
                Primitive.OpenMenu p => OpenMenu(p),
                Primitive.CloseMenus => CloseMenus(),
                Primitive.PressButton p => PressButton(p),
                Primitive.LoadMatch p => LoadMatch(p),
                Primitive.ContinueSave p => ContinueSave(p),
                Primitive.Restart => Restart(),
                Primitive.QuitToMenu => QuitToMenu(),
                Primitive.Capture p => Capture(p),
                _ => _receipts.Rejected(Frame, RejectionReasons.Other, "unknown primitive " + primitive.GetType().Name),
            };
        }
        catch (NotInMatch e)
        {
            return _receipts.Rejected(Frame, RejectionReasons.Other, e.Message);
        }
    }

    public Capabilities Probe() => _capabilities;

    // ---------------------------------------------------------------- lifecycle (from ModEntry's hooks)

    /// <summary>Re-run the probe; called at startup and at each Match start.</summary>
    public void Reprobe()
    {
        _capabilities = ProbeRunner.Run(AllCapabilities());
        foreach (var (name, status) in _capabilities.Entries)
            if (!status.IsOk)
                _log($"capability {name} degraded: {status.DegradedReason}");
    }

    /// <summary>A new Match started or was restarted: a new Match id, old receipts closed.</summary>
    public void OnMatchStarted()
    {
        _matchNumber++;
        _receipts.Clear();
        Reprobe();
    }

    /// <summary>The Match was quit.</summary>
    public void OnMatchEnded() => _receipts.Clear();

    // ---------------------------------------------------------------- probe registry

    private static IEnumerable<CapabilitySpec> AllCapabilities() =>
        ScreenNeeds()
            .Concat(BoardNeeds())
            .Concat(TowerLensNeeds())
            .Concat(TowerTypesNeeds())
            .Concat(PlacementNeeds())
            .Concat(MapNeeds())
            .Concat(HeroNeeds())
            .Concat(ProfileNeeds())
            .Concat(UiNeeds())
            .Concat(PlaceNeeds())
            .Concat(TowerPrimitiveNeeds())
            .Concat(AbilityTargetNeeds())
            .Concat(HeroPanelNeeds())
            .Concat(PrimeNeeds())
            .Concat(RoundNeeds())
            .Concat(MenuNeeds())
            .Concat(CaptureNeeds());

    /// <summary>The capability checked before a primitive reaches the game; null when the primitive checks its own.</summary>
    private static string? CapabilityOf(Primitive p) => p switch
    {
        Primitive.Prime prime => ProbeRunner.Prim(nameof(Primitive.Prime), prime.Kind),
        // Which one depends on the Ability's input class: PrimeAbility checks it once it has read it.
        Primitive.PrimeAbility => null,
        // A menu name of a Screen whose capability is degraded is refused here, before the game sees it.
        Primitive.OpenMenu om when UiPaths.ScreenOfMenuName(om.Name) is { } screen => CapabilityNames.OpenMenu(screen),
        _ => ProbeRunner.Prim(p.GetType().Name),
    };

    private static CapabilitySpec Spec(string name, params Need[] needs) => new(name, needs);
}
