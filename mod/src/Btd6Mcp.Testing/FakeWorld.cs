using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using Btd6Mcp.Core.Contract;
using Btd6Mcp.Core.Events;
using Btd6Mcp.Core.Helpers;
using Btd6Mcp.Core.Ports;

namespace Btd6Mcp.Testing;

/// <summary>
/// A second, simplified BTD6 behind the game seam (design §1.1), for tests and FakeHost. It
/// behaves as research 07 says the game does: callbacks arrive frames later; a placement on the
/// Track is refused and charges nothing; Rounds are 0-based inside and 1-based in the DTOs;
/// Cash short means the upgrade callback says no and nothing is charged. Call <see cref="Tick"/>
/// once per frame (ManualFrames.OnUpdate). Main thread only.
/// </summary>
public sealed class FakeWorld : IGameWorld
{
    /// <summary>A 32×24 JPEG, generated (not a game frame).</summary>
    public const string FrameJpeg =
        "/9j/2wBDABQODxIPDRQSEBIXFRQYHjIhHhwcHj0sLiQySUBMS0dARkVQWnNiUFVtVkVGZIhlbXd7gYKBTmCNl4x9lnN+gXz/2wBDARUXFx4aHjshITt8U0ZTfHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHz/wAARCAAYACADASIAAhEBAxEB/8QAFQABAQAAAAAAAAAAAAAAAAAAAAP/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/8QAFgEBAQEAAAAAAAAAAAAAAAAAAAME/8QAFBEBAAAAAAAAAAAAAAAAAAAAAP/aAAwDAQACEQMRAD8AkAxoAAAAAAP/2Q==";

    /// <summary>The fake camera: image pixel = ((x + 160) / 10, (120 - y) / 10) on a 32×24 frame.</summary>
    public const int FrameWidth = 32, FrameHeight = 24;

    private sealed class Tower
    {
        public int Id;
        public string Type = "";
        public int[] Tiers = new int[3];
        public WorldPosition At = new(0, 0);
        public double Invested;
        public string Targeting = "First";
        public WorldPosition? TargetPoint;
        public int? ParagonDegree;
        public Dictionary<string, double> Cooldown = new();
    }

    private sealed class Popup
    {
        public PopupView View = new("", "", Array.Empty<string>());
        public Action<string>? OnPress;

        /// <summary>The game pauses the Match behind it (the Profile level-up overlay).</summary>
        public bool PausesMatch;
    }

    private sealed class MatchState
    {
        public string Id = "";
        public ModeFacts Mode = new("", "", "", false);
        public double Cash;
        public int Lives;
        public int Round0;
        public int End0;
        public bool Running;
        public double RoundLeft;
        public bool Fast;
        public bool AutoStart;
        public bool Freeplay;
        public MatchSpec Spec = new();
    }

    private readonly WorldSpec _spec;
    private readonly Journal _journal;
    private readonly Dictionary<int, Tower> _towers = new();
    private readonly Dictionary<string, Receipt> _receipts = new();
    private readonly List<(long Due, string Id, Func<Receipt> Resolve)> _scheduled = new();
    private readonly Dictionary<string, int> _counts = new();
    private readonly Dictionary<string, int> _powers;
    private readonly Dictionary<string, int> _instas;
    private readonly HashSet<string> _ownedShelf;
    private readonly Dictionary<string, double> _shelfPrice;
    private readonly HashSet<string> _ownedKnowledge, _unlockedTowers, _unlockedHeroes;
    private readonly Dictionary<string, ModeFacts> _lobby;
    private readonly Dictionary<string, int> _saves;

    private string _screen;
    private Popup? _popup;
    private int _transitionLeft;
    private string? _afterTransition;
    private int _loadingLeft;
    private int _popupClosingLeft;
    private Action? _afterPopupClose;
    private Action? _afterLoad;
    private int _loadElapsed;
    private bool _loadPopupShown;
    private MatchState? _match;
    private long _frame;
    private int _nextReceipt, _nextTower = 1, _nextMatch;
    private (string Kind, string Item)? _prime;

    /// <summary>An Ability whose targeting mode is open: pressed, waiting for the click on its Ability Target.</summary>
    private (int Tower, string Ability)? _abilityPrime;
    private (string Kind, string Id)? _selected;
    private string? _pendingHero;
    private double _mm;
    private int _kp;
    private long _xp;
    private HeroSpec? _hero;

    public FakeWorld(WorldSpec spec, Journal journal)
    {
        _spec = spec;
        _journal = journal;
        _screen = spec.Screen;
        _transitionLeft = spec.TransitioningFrames;
        _loadingLeft = spec.LoadingFrames;
        if (spec.Popup is { } p) _popup = new Popup { View = p };
        _powers = spec.Powers.ToDictionary(p => p.Id, p => p.Count);
        _instas = spec.Instas.ToDictionary(i => $"{i.Type}:{i.Tiers}", i => i.Count);
        _ownedShelf = spec.Shelf.Where(s => s.Owned).Select(s => s.Id).ToHashSet();
        _shelfPrice = spec.Shelf.ToDictionary(s => s.Id, s => s.Price);
        _ownedKnowledge = spec.Profile.OwnedKnowledge.ToHashSet();
        _unlockedTowers = spec.Profile.UnlockedTowers.ToHashSet();
        _unlockedHeroes = spec.Profile.UnlockedHeroes.ToHashSet();
        _lobby = new Dictionary<string, ModeFacts>(spec.LobbyModes);
        _saves = new Dictionary<string, int>(spec.Saves);
        _mm = spec.Profile.MonkeyMoney;
        _kp = spec.Profile.KnowledgePoints;
        _xp = spec.Profile.Xp;
        _hero = spec.Hero;
        SelectedHero = spec.SelectedHero;
        if (spec.Match is { } m && spec.Mode is { } mode) _match = NewMatchState(m, mode);
        foreach (var t in spec.Towers)
        {
            UpgradePlanner.TryParse(t.Tiers, out var tiers);
            _towers[t.Id] = new Tower
            {
                Id = t.Id, Type = t.Type, Tiers = tiers, At = t.At, Targeting = t.Targeting,
                Invested = t.Invested ?? TypeOf(t.Type)?.Cost ?? 0, ParagonDegree = t.ParagonDegree,
            };
            _nextTower = Math.Max(_nextTower, t.Id + 1);
        }
    }

    // ---------------- what tests look at ----------------

    /// <summary>Every primitive Actuate received, in order (refused by GatedWorld ones never get here).</summary>
    public List<Primitive> Actuated { get; } = new();

    public IEnumerable<Primitive> ActuatedActions => Actuated.Where(p => p.IsAction);

    /// <summary>Every UI path pressed.</summary>
    public List<string> Pressed { get; } = new();

    public string? SelectedHero { get; private set; }
    public string ScreenId => _screen;
    public double? Cash => _match?.Cash;
    public double MonkeyMoney => _mm;

    // ---------------- per frame ----------------

    public void Tick()
    {
        _frame++;
        foreach (var due in _scheduled.Where(s => s.Due <= _frame).ToList())
        {
            _scheduled.Remove(due);
            _receipts[due.Id] = due.Resolve();
        }
        if (_transitionLeft > 0 && --_transitionLeft == 0 && _afterTransition is { } next)
        {
            _screen = next;
            _afterTransition = null;
            if (_spec.LobbyOnOpen.TryGetValue(next, out var lobby)) _lobby[next] = lobby;
        }
        if (_popupClosingLeft > 0 && --_popupClosingLeft == 0 && _afterPopupClose is { } closed)
        {
            _afterPopupClose = null;
            closed();
        }
        if (_loadingLeft > 0 && _spec.LoadPopup is { } lp && !_loadPopupShown && ++_loadElapsed >= lp.AfterFrames)
        {
            _loadPopupShown = true;
            _popup = new Popup { View = lp.Popup };
        }
        // A popup on top of a load pauses it until the popup is answered (live, 58.2: Modded Client after START).
        if (_loadingLeft > 0 && _popup is null && --_loadingLeft == 0 && _afterLoad is { } done)
        {
            _afterLoad = null;
            done();
        }
        if (_match is { Running: true } m && ScreenRoutes.MatchScreens.Contains(_screen) && _screen == ScreenIds.InMatch && _popup is not { PausesMatch: true })
        {
            m.RoundLeft -= m.Fast ? 3 : 1;
            if (m.RoundLeft <= 0) EndRound(m);
        }
        // Cooldowns tick only while a Round runs (live, 58.2), and not while a popup pauses the
        // Match (inferred from the pause, not observed live).
        if (_match is { Running: true } && _popup is not { PausesMatch: true })
            foreach (var t in _towers.Values)
                foreach (var k in t.Cooldown.Keys.ToList())
                    t.Cooldown[k] = Math.Max(0, t.Cooldown[k] - 1 / 60.0);
    }

    // ---------------- Observe ----------------

    public Observation Observe(LensSet lenses)
    {
        // Like GameWorld, a lens Probe reports degraded is not read.
        var probe = Probe();
        var want = lenses.Lenses.Where(l => probe.IsOk("lens." + l)).ToHashSet();
        var inMatchScreen = ScreenRoutes.MatchScreens.Contains(_screen) && _match is not null;
        Dictionary<string, Receipt>? receipts = null;
        if (lenses.Receipts is { } ids)
        {
            receipts = new Dictionary<string, Receipt>();
            foreach (var id in ids) if (_receipts.TryGetValue(id, out var r)) receipts[id] = r;
        }
        return new Observation(
            Screen(),
            Match: want.Contains(Lenses.Match) && _match is not null && inMatchScreen ? new MatchView(_match.Id, !_match.Mode.Flaggable) : null,
            Board: want.Contains(Lenses.Board) && inMatchScreen ? Board() : null,
            Tower: want.Contains(Lenses.Tower) && inMatchScreen && lenses.Tower is { } tid && _towers.ContainsKey(tid) ? Detail(_towers[tid]) : null,
            TowerTypes: want.Contains(Lenses.TowerTypes) ? _spec.TowerTypes.Select(TypeView).ToList() : null,
            Placement: want.Contains(Lenses.Placement) && lenses.Placement is { } pq ? PlacementOf(pq.Type, new WorldPosition(pq.X, pq.Y)) : null,
            Map: want.Contains(Lenses.Map) && _match is not null ? MapOf() : null,
            Hero: want.Contains(Lenses.Hero) && _hero is not null ? HeroView(withPanel: true) : null,
            Inventory: want.Contains(Lenses.Inventory) ? Inventory() : null,
            Profile: want.Contains(Lenses.Profile) ? Profile() : null,
            Names: want.Contains(Lenses.Names) && lenses.NamesKind is { } kind ? new NamesView(kind, Names(kind)) : null,
            Ui: want.Contains(Lenses.Ui) ? new UiView(lenses.UiPath, Buttons()) : null,
            Receipts: receipts);
    }

    private ScreenView Screen()
    {
        var mode = ScreenRoutes.MatchScreens.Contains(_screen) ? _match?.Mode : _lobby.TryGetValue(_screen, out var l) ? l : null;
        return new ScreenView(
            _screen,
            _screen == ScreenIds.InMatch && _match is not null ? (_match.Running ? MatchPhases.RoundRunning : MatchPhases.BetweenRounds) : null,
            Transitioning: _transitionLeft != 0,
            Loading: _loadingLeft != 0 || _screen == ScreenIds.Loading,
            Popup: _popup?.View,
            Mode: mode is null ? null : mode with { AccountFlagged = _spec.Profile.AccountFlagged });
    }

    private BoardView Board()
    {
        var m = _match!;
        return new BoardView(m.Cash, m.Lives, m.Round0 + 1, m.End0 + 1, m.Fast ? Speeds.Fast : Speeds.Normal, m.AutoStart,
            _towers.Values.OrderBy(t => t.Id).Select(TowerView).ToList(),
            _hero is null ? null : HeroView(withPanel: false));
    }

    private TowerView TowerView(Tower t) => new(t.Id, t.Type, Tiers(t), t.At, t.Targeting,
        Enumerable.Range(0, 3).Select(p => !IsHero(t) && NextPrice(t, p) is { } price && Blocked(t, p) is null ? (double?)price : null).ToList(),
        SellValue(t),
        AbilitiesOf(t).Where(a => !t.Cooldown.TryGetValue(a.Id, out var c) || c <= 0).Select(a => a.Id).ToList(),
        t.ParagonDegree,
        IsHero(t) ? _hero!.Level : null);

    private TowerDetailView Detail(Tower t)
    {
        var type = TypeOf(t.Type);
        var paths = Enumerable.Range(0, IsHero(t) ? 0 : 3).Select(p =>
        {
            var price = NextPrice(t, p);
            var blocked = Blocked(t, p);
            var reason = blocked ?? (price is null ? RejectionReasons.TierBlocked : _match!.Cash < price ? RejectionReasons.CannotAfford : null);
            return new UpgradePathView(p, t.Tiers[p], price is null ? null : $"{type?.Name} {PathLabel(p)} {t.Tiers[p] + 1}", price, reason is null, reason);
        }).ToList();
        ParagonView? paragon = null;
        if (type?.ParagonPrice is { } pp)
        {
            if (t.ParagonDegree is { } d) paragon = new ParagonView(false, null, d, RejectionReasons.TierBlocked);
            else if (!t.Tiers.Contains(5)) paragon = new ParagonView(false, pp, null, RejectionReasons.TierBlocked);
            else paragon = new ParagonView(_match!.Cash >= pp, pp, null, _match.Cash >= pp ? null : RejectionReasons.CannotAfford);
        }
        return new TowerDetailView(t.Id, t.Type, Tiers(t), t.At, t.Targeting, type?.Targeting ?? new List<string>(), paths,
            AbilitiesOf(t).Select(a =>
            {
                var cd = t.Cooldown.TryGetValue(a.Id, out var c) ? c : 0;
                var unsupported = AbilityInputs.WhyUnsupported(a.InputModeOrDefault, a.Target, Probe());
                // Like GameWorld: the input's data is read only for a target the mod may use.
                return new AbilityView(a.Id, a.Name, cd <= 0, Math.Round(cd, 1), a.Target,
                    a.Target is AbilityTargets.Tower or AbilityTargets.TowerThenPosition && unsupported is null
                        ? ValidTargets(t, a).Select(v => v.Id).ToList() : null,
                    a.InputModeOrDefault, unsupported);
            }).ToList(),
            SellValue(t), type?.CanTargetPoint ?? false, paragon, IsHero(t) ? _hero!.Level : null);
    }

    private static string PathLabel(int p) => p switch { 0 => "top", 1 => "middle", _ => "bottom" };

    private TowerTypeView TypeView(TowerTypeSpec t) =>
        new(t.Id, t.Name, t.Kind, _match is null ? null : t.Cost, t.Locked);

    private PlacementView PlacementOf(string type, WorldPosition at)
    {
        var t = TypeOf(type);
        if (t is null) return new PlacementView(type, at, false, null, RejectionReasons.Other);
        var ok = CanStand(at);
        return new PlacementView(type, at, ok, t.Cost, ok ? null : RejectionReasons.InvalidPlacement);
    }

    private bool CanStand(WorldPosition at) =>
        Math.Abs(at.X) <= PlacementAdvisor.HalfWidth && Math.Abs(at.Y) <= PlacementAdvisor.HalfHeight
        && !_spec.Track.Any(r => at.X >= Math.Min(r.X1, r.X2) && at.X <= Math.Max(r.X1, r.X2)
                              && at.Y >= Math.Min(r.Y1, r.Y2) && at.Y <= Math.Max(r.Y1, r.Y2));

    private MapView MapOf() => new(_match!.Mode.Map, _spec.Maps.FirstOrDefault(m => m.Id == _match.Mode.Map)?.Display ?? _match.Mode.Map,
        _spec.Track.Select(r => new PlacementAreaView(AreaKinds.Track, new[]
        {
            new WorldPosition(r.X1, r.Y1), new WorldPosition(r.X2, r.Y1), new WorldPosition(r.X2, r.Y2), new WorldPosition(r.X1, r.Y2),
        })).ToList(),
        new List<TrackView>());

    /// <summary>The Hero Panel shop control selling the Geraldo item with this bare name.</summary>
    private HeroPanelControl? ShopControl(string itemName) =>
        _hero is null ? null : HeroPanel().FirstOrDefault(x => x.Kind == HeroPanelKinds.ShopItem && x.Id == HeroPanelIds.ShopItem(itemName));

    private double? LevelUpPrice() => _hero!.Level >= 20 ? null : _hero.LevelUpPrice;

    private HeroView HeroView(bool withPanel) =>
        new(_hero!.Type, _hero.TowerId, _hero.Level, LevelUpPrice(), withPanel ? HeroPanel() : null);

    /// <summary>
    /// The Hero Panel as GameWorld builds it: <c>level_up</c> for every Hero, Geraldo's shop
    /// only for Geraldo, then the Hero's own controls.
    /// </summary>
    private List<HeroPanelControl> HeroPanel()
    {
        var panel = new List<HeroPanelControl>();
        var cash = _match?.Cash ?? 0;
        if (LevelUpPrice() is double p)
            panel.Add(new HeroPanelControl(HeroPanelIds.LevelUp, HeroPanelKinds.Button, "Level up", p <= cash, p,
                p <= cash ? null : RejectionReasons.CannotAfford));
        else
            panel.Add(new HeroPanelControl(HeroPanelIds.LevelUp, HeroPanelKinds.Button, "Level up", false, null, RejectionReasons.TierBlocked));
        if (_hero!.Type == HeroTypes.Geraldo) panel.AddRange(_spec.GeraldoShop);
        panel.AddRange(_hero.Panel);
        return panel;
    }

    private bool IsHero(Tower t) => _hero is not null && _hero.TowerId == t.Id;

    private InventoryView Inventory() => new(
        _powers.Select(kv => new OwnedPower(kv.Key, kv.Value)).ToList(),
        _instas.Select(kv => { var parts = kv.Key.Split(':'); return new OwnedInsta(parts[0], parts[1], kv.Value); }).ToList());

    private ProfileView Profile() => new(_mm, _kp, _xp, _ownedKnowledge.OrderBy(x => x).ToList(),
        _unlockedTowers.OrderBy(x => x).ToList(), _unlockedHeroes.OrderBy(x => x).ToList(), _spec.Profile.AccountFlagged,
        // Like GameWorld, the Selected Hero is not read while Probe reports it degraded.
        Probe().IsOk(CapabilityNames.SelectedHero) ? SelectedHero : null);

    private IReadOnlyList<NameEntry> Names(string kind) => kind switch
    {
        "tower_type" => _spec.TowerTypes.Select(t => new NameEntry(t.Id, t.Name)).ToList(),
        "hero" => _spec.TowerTypes.Where(t => t.Kind == TowerTypeKinds.Hero).Select(t => new NameEntry(t.Id, t.Name)).ToList(),
        "map" => _spec.Maps,
        "difficulty" => _spec.Difficulties,
        "mode" => _spec.Modes,
        "power" => _spec.Powers.Select(p => new NameEntry(p.Id, p.Name))
                       .Concat(_spec.Shelf.Where(s => s.Kind == PurchaseKinds.Power).Select(s => new NameEntry(s.Id, s.Name)))
                       .GroupBy(e => e.Id).Select(g => g.First()).ToList(),
        "save" => _saves.Select(kv => new NameEntry(kv.Key, $"round {kv.Value}")).ToList(),
        "insta_pack" => ShelfNames(PurchaseKinds.InstaMonkey),
        _ => ShelfNames(kind),
    };

    /// <summary>The Map's display name, as GameWorld localises it; null when the world lists none.</summary>
    private string? MapName(string map) => _spec.Maps.FirstOrDefault(m => m.Id == map)?.Display;

    private List<NameEntry> ShelfNames(string kind) =>
        _spec.Shelf.Where(s => s.Kind == kind).Select(s => new NameEntry(s.Id, s.Name)).ToList();

    private IReadOnlyList<UiButton> Buttons()
    {
        var list = new List<UiButton>();
        if (_popup is { } p)
        {
            list.AddRange(p.View.Buttons.Select(b => new UiButton(UiPaths.PopupButton(b), b, true)));
            return list;
        }
        foreach (var (kind, shop) in UiPaths.Shop)
        {
            if (shop.Screen != _screen) continue;
            list.AddRange(_spec.Shelf.Where(s => s.Kind == kind).Select(s => new UiButton(UiPaths.ShopItem(kind, s.Id), s.Name, true)));
        }
        if (_selected is { } sel && UiPaths.Shop[sel.Kind].Screen == _screen && Shelf(sel.Id) is { } item)
            list.Add(new UiButton(UiPaths.BuyButton(sel.Kind), Price(_shelfPrice[item.Id]), CanBuy(item)));
        if (_screen == ScreenIds.HeroSelect)
        {
            // Like the game (live, 58.2): every tile has the same path and a price or its own name for a label.
            list.AddRange(_spec.TowerTypes.Where(t => t.Kind == TowerTypeKinds.Hero)
                .Select(t => new UiButton(HeroTileObject, t.Locked ? Price(t.Cost) : "HeroBtn(Clone)", true)));
            // The select button is active only while the shown Hero is not the selected one (live, 58.2):
            // for the selected one HeroSelectCosts lists no Button and "Selected" is plain text.
            if (DisplayedHero is { } shown && shown != SelectedHero)
                list.Add(new UiButton(UiPaths.HeroConfirm, UiPaths.HeroSelectLabel, true));
        }
        if (_screen == ScreenIds.Victory) list.Add(new UiButton(UiPaths.FreeplayButton, "Free Play", true));
        if (_screen == ScreenIds.Defeat)
            list.Add(new UiButton(UiPaths.DefeatContinueButton, Price(_spec.DefeatContinuePrice), _mm >= _spec.DefeatContinuePrice));
        return list;
    }

    /// <summary>The GameObject path every hero select tile shares (live, 58.2).</summary>
    public const string HeroTileObject = "/Canvas/HeroDetailsScreen/LeftSideGroup/VerticalGroup/HeroSelectButtons/SelectHero/Heroes/HeroBtn(Clone)";

    /// <summary>The Hero the hero screen's detail panel shows: the last tile pressed, else the selected Hero.</summary>
    private string? DisplayedHero => _pendingHero ?? SelectedHero;

    private static string Price(double p) => p.ToString("#,0", CultureInfo.InvariantCulture);

    // ---------------- Actuate ----------------

    public Receipt Actuate(Primitive p)
    {
        Actuated.Add(p);
        var name = p.GetType().Name;
        _counts[name] = _counts.TryGetValue(name, out var c) ? c + 1 : 1;
        var script = _spec.Scripts.FirstOrDefault(s => s.Primitive == name && (s.Nth == 0 || s.Nth == _counts[name]));
        if (script?.Throw is { } boom) throw new InvalidOperationException(boom);

        var id = "r" + (++_nextReceipt).ToString(CultureInfo.InvariantCulture);
        Func<Receipt> resolve = script?.Reject is { } reason
            ? () => new Receipt(id, ReceiptStatus.Rejected, Reason: reason, Raw: "scripted")
            : script?.AcceptOnly == true ? () => new Receipt(id, ReceiptStatus.Accepted, Raw: "scripted")
            : () => Apply(id, p);
        var delay = script?.Frames ?? p switch
        {
            Primitive.Place or Primitive.Upgrade or Primitive.UpgradeParagon or Primitive.Sell or Primitive.Commit => _spec.CallbackFrames,
            Primitive.Capture => 1,
            // Like GameWorld: a Power prime that does not take is refused only once its wait for
            // the game's power mode ran out (PowerInputs.PrimeFrames), not at once.
            Primitive.Prime { Kind: PrimeKinds.Power } when _spec.PointerOffMap => PowerInputs.PrimeFrames + 1,
            _ => 0,
        };
        var pending = new Receipt(id, ReceiptStatus.Pending);
        _receipts[id] = pending;
        if (script?.Never == true) return pending;
        if (delay <= 0)
        {
            var r = resolve();
            _receipts[id] = r;
            return r;
        }
        _scheduled.Add((_frame + delay, id, resolve));
        return pending;
    }

    private Receipt Apply(string id, Primitive p)
    {
        Receipt Ok(int? tower = null) => new(id, ReceiptStatus.Accepted, tower);
        Receipt No(string reason, string? raw = null) => new(id, ReceiptStatus.Rejected, Reason: reason, Raw: raw);
        var m = _match;
        var inMatch = _screen == ScreenIds.InMatch && m is not null;
        if (_popup is not null && p is not Primitive.PressButton && p is not Primitive.Capture)
            return No(RejectionReasons.Other, "a popup blocks input");

        switch (p)
        {
            case Primitive.Place pl:
            {
                if (!inMatch) return No(RejectionReasons.Other, "not in a match");
                var type = TypeOf(pl.TowerType);
                if (type is null) return No(RejectionReasons.Other, "unknown tower type");
                if (type.Locked) return No(RejectionReasons.Locked);
                if (type.Kind == TowerTypeKinds.Hero && _hero?.TowerId is not null) return No(RejectionReasons.TowerLimit);
                if (!CanStand(pl.At)) return No(RejectionReasons.InvalidPlacement);
                if (m!.Cash < type.Cost) return No(RejectionReasons.CannotAfford);
                m.Cash -= type.Cost;
                var t = AddTower(type.Id, new int[3], pl.At, type.Cost);
                if (type.Kind == TowerTypeKinds.Hero)
                {
                    _hero ??= new HeroSpec { Type = type.Id };
                    _hero.TowerId = t.Id;
                }
                return Ok(t.Id);
            }
            case Primitive.Upgrade up:
            {
                if (!inMatch || !_towers.TryGetValue(up.TowerId, out var t)) return No(RejectionReasons.Other, "no such tower");
                if (Blocked(t, up.Path) is { } b) return No(b);
                if (NextPrice(t, up.Path) is not { } price) return No(RejectionReasons.TierBlocked);
                if (m!.Cash < price) return No(RejectionReasons.CannotAfford);
                m.Cash -= price;
                t.Invested += price;
                t.Tiers[up.Path]++;
                _journal.Append(GameEvents.TowerUpgraded, m.Round0 + 1, new JsonObject { ["tower"] = t.Id, ["tiers"] = Tiers(t) });
                return Ok(t.Id);
            }
            case Primitive.UpgradeParagon pg:
            {
                if (!inMatch || !_towers.TryGetValue(pg.TowerId, out var t)) return No(RejectionReasons.Other, "no such tower");
                var price = TypeOf(t.Type)?.ParagonPrice;
                if (price is null || !t.Tiers.Contains(5) || t.ParagonDegree is not null) return No(RejectionReasons.TierBlocked);
                if (m!.Cash < price) return No(RejectionReasons.CannotAfford);
                m.Cash -= price.Value;
                t.Invested += price.Value;
                t.ParagonDegree = 1;
                _journal.Append(GameEvents.TowerUpgraded, m.Round0 + 1, new JsonObject { ["tower"] = t.Id, ["paragon"] = true });
                return Ok(t.Id);
            }
            case Primitive.Sell s:
            {
                if (!inMatch || !_towers.TryGetValue(s.TowerId, out var t)) return No(RejectionReasons.Other, "no such tower");
                m!.Cash += SellValue(t);
                _towers.Remove(t.Id);
                if (_hero?.TowerId == t.Id) _hero.TowerId = null;
                _journal.Append(GameEvents.TowerSold, m.Round0 + 1, new JsonObject { ["tower"] = t.Id });
                return Ok(t.Id);
            }
            case Primitive.SetTargeting st:
            {
                if (!inMatch || !_towers.TryGetValue(st.TowerId, out var t)) return No(RejectionReasons.Other, "no such tower");
                if (!(TypeOf(t.Type)?.Targeting.Contains(st.Targeting) ?? false)) return No(RejectionReasons.Other, "no such targeting");
                t.Targeting = st.Targeting;
                return Ok(t.Id);
            }
            case Primitive.SetTargetPoint sp:
            {
                if (!inMatch || !_towers.TryGetValue(sp.TowerId, out var t)) return No(RejectionReasons.Other, "no such tower");
                if (!(TypeOf(t.Type)?.CanTargetPoint ?? false)) return No(RejectionReasons.Other, "no target point");
                t.TargetPoint = sp.At;
                return Ok(t.Id);
            }
            case Primitive.ActivateAbility aa:
            {
                if (!inMatch || !_towers.TryGetValue(aa.TowerId, out var t)) return No(RejectionReasons.Other, "no such tower");
                var a = AbilitiesOf(t).FirstOrDefault(x => x.Id == aa.Ability);
                if (a is null) return No(RejectionReasons.Other, "no such ability");
                // Like GameWorld: a targeted Ability goes through PrimeAbility, its own button.
                if (a.Target != AbilityTargets.None) return No(RejectionReasons.Other, "needs an Ability Target");
                if (t.Cooldown.TryGetValue(a.Id, out var cd) && cd > 0) return No(RejectionReasons.NotReady);
                t.Cooldown[a.Id] = a.CooldownSec;
                _journal.Append(GameEvents.AbilityCast, m!.Round0 + 1, new JsonObject { ["tower"] = t.Id, ["ability"] = a.Id });
                return Ok(t.Id);
            }
            case Primitive.PrimeAbility pa:
            {
                if (!inMatch || !_towers.TryGetValue(pa.TowerId, out var t)) return No(RejectionReasons.Other, "no such tower");
                var a = AbilitiesOf(t).FirstOrDefault(x => x.Id == pa.Ability);
                if (a is null) return No(RejectionReasons.Other, "no such ability");
                // Like GameWorld: an Ability with no Ability Target is pressed through ActivateAbility.
                if (a.Target == AbilityTargets.None) return No(RejectionReasons.Other, "this Ability takes no target; use ActivateAbility");
                if (a.Target != pa.Target) return No(RejectionReasons.UiChanged, $"the Ability's target is {a.Target}, not {pa.Target}");
                // Like GameWorld: the capability of the Ability's input class, checked once it is known.
                var capability = AbilityInputs.CapabilityOf(a.InputModeOrDefault);
                var caps = Probe();
                if (!caps.IsOk(capability)) return No(RejectionReasons.Other, "unsupported: " + caps.Entries[capability].DegradedReason);
                if (t.Cooldown.TryGetValue(a.Id, out var cd) && cd > 0) return No(RejectionReasons.NotReady);
                if (_prime is not null || _abilityPrime is not null) return No(RejectionReasons.Other, "something is already primed");
                _abilityPrime = (t.Id, a.Id);
                return Ok();
            }
            case Primitive.PanelControl pc:
            {
                if (!inMatch || _hero?.TowerId != pc.TowerId) return No(RejectionReasons.Other, "no hero");
                var control = HeroPanel().FirstOrDefault(x => x.Id == pc.Control);
                if (control is null) return No(RejectionReasons.UiChanged);
                // Like GameWorld: a Geraldo item is placed only through Prime then Commit (ADR 0004).
                if (control.Kind == HeroPanelKinds.ShopItem) return No(RejectionReasons.Other, "unknown Hero Panel control " + pc.Control);
                if (!control.Available) return No(control.Reason ?? RejectionReasons.NotReady);
                if (control.Price is { } price)
                {
                    if (m!.Cash < price) return No(RejectionReasons.CannotAfford);
                    m.Cash -= price;
                }
                if (control.Id == HeroPanelIds.LevelUp) LevelUpHero(m!.Round0 + 1);
                return Ok(pc.TowerId);
            }
            case Primitive.Prime { Kind: PrimeKinds.Power } pr:
            {
                if (!inMatch) return No(RejectionReasons.Other, "not in a match");
                if (!_powers.TryGetValue(pr.Item, out var n) || n <= 0) return No(RejectionReasons.NoneOwned);
                // Like GameWorld: the capability of the Power's input class (PowerInputs).
                var capability = PowerInputs.CapabilityOf(PowerInputs.ClassOf(pr.Item));
                var caps = Probe();
                if (!caps.IsOk(capability)) return No(RejectionReasons.Other, "unsupported: " + caps.Entries[capability].DegradedReason);
                if (_prime is not null || _abilityPrime is not null) return No(RejectionReasons.Other, "something is already primed");
                // Research 10 §2.1: PrimePower only stores the Power; CheckPrimes enters power mode
                // later, and only while the real pointer is over the map and outside the Powers
                // menu. GameWorld then clears the stored Power, so nothing stays primed.
                if (_spec.PointerOffMap) return No(RejectionReasons.UiChanged, "the game did not enter its power mode (the pointer is not over the map)");
                _prime = (pr.Kind, pr.Item);
                return Ok();
            }
            case Primitive.Prime pr:
            {
                if (!inMatch) return No(RejectionReasons.Other, "not in a match");
                switch (pr.Kind)
                {
                    case PrimeKinds.Insta when _instas.TryGetValue(pr.Item, out var k) && k > 0:
                    // Like GameWorld's GetGeraldoItemWithName: the bare item name, not the panel control id.
                    case PrimeKinds.ShopItem when ShopControl(pr.Item) is { Available: true }:
                        _prime = (pr.Kind, pr.Item);
                        return Ok();
                    default:
                        return No(RejectionReasons.NoneOwned);
                }
            }
            case Primitive.Commit cm when _abilityPrime is { } ap:
                return inMatch ? CommitAbility(id, ap.Tower, ap.Ability, cm) : No(RejectionReasons.Other, "not in a match");
            case Primitive.Commit cm:
            {
                if (!inMatch || _prime is not { } prime) return No(RejectionReasons.Other, "nothing primed");
                switch (prime.Kind)
                {
                    case PrimeKinds.Power:
                        return CommitPower(id, prime.Item, cm);
                    case PrimeKinds.Insta:
                    {
                        if (!CanStand(cm.At)) return No(RejectionReasons.InvalidPlacement);
                        var parts = prime.Item.Split(':');
                        UpgradePlanner.TryParse(parts[1], out var tiers);
                        _instas[prime.Item]--;
                        _prime = null;
                        var t = AddTower(parts[0], tiers, cm.At, 0);
                        return Ok(t.Id);
                    }
                    default:
                    {
                        var control = ShopControl(prime.Item)!;
                        if (!CanStand(cm.At)) return No(RejectionReasons.InvalidPlacement);
                        if (control.Price is { } price)
                        {
                            if (m!.Cash < price) return No(RejectionReasons.CannotAfford);
                            m.Cash -= price;
                        }
                        _prime = null;
                        return Ok();
                    }
                }
            }
            case Primitive.CancelPrime:
                _prime = null;
                _abilityPrime = null;
                return Ok();
            case Primitive.StartRound:
            {
                if (!inMatch) return No(RejectionReasons.Other, "not in a match");
                if (m!.Running) return No(RejectionReasons.NotReady);
                StartRound(m);
                return Ok();
            }
            case Primitive.SetFastForward ff:
                if (!inMatch) return No(RejectionReasons.Other, "not in a match");
                m!.Fast = ff.On;
                return Ok();
            case Primitive.SetAutoStart au:
                if (!inMatch) return No(RejectionReasons.Other, "not in a match");
                m!.AutoStart = au.On;
                return Ok();
            case Primitive.OpenMenu om:
            {
                if (!ScreenRoutes.MenuScreens.Contains(_screen)) return No(RejectionReasons.Other, "menus are not open");
                if (_transitionLeft != 0) return No(RejectionReasons.NotReady, "a menu transition is running");
                var target = UiPaths.MenuForScreen.FirstOrDefault(kv => kv.Value == om.Name).Key;
                if (target is null || _spec.StuckMenus.Contains(om.Name))
                {
                    // The game takes the name and never finishes opening it: transitioning for ever,
                    // and the receipt never settles (GameWorld gives up after 600 frames).
                    _screen = target ?? ScreenIds.OtherMenu;
                    _transitionLeft = -1;
                    _afterTransition = null;
                    return new Receipt(id, ReceiptStatus.Pending);
                }
                // The hero screen opens on the selected Hero's details.
                if (target == ScreenIds.HeroSelect) _pendingHero = null;
                TransitionTo(target);
                return Ok();
            }
            case Primitive.CloseMenus:
                if (!ScreenRoutes.MenuScreens.Contains(_screen)) return No(RejectionReasons.Other, "menus are not open");
                TransitionTo(ScreenIds.MainMenu);
                return Ok();
            case Primitive.PressButton pb:
                return Press(id, pb.UiPath);
            case Primitive.LoadMatch lm:
            {
                if (!ScreenRoutes.MenuScreens.Contains(_screen)) return No(RejectionReasons.Other, "not on a menu");
                if (_spec.Maps.All(x => x.Id != lm.Map)) return No(RejectionReasons.Locked, "no such map");
                _saves.Remove(lm.Map);
                Load(() => BeginMatch(new ModeFacts(lm.Map, lm.Difficulty, lm.Mode, _spec.NewMatch.Flaggable, MapName: MapName(lm.Map)), _spec.NewMatch.GameRound,
                    GameEvents.MatchStarted));
                return Ok();
            }
            case Primitive.ContinueSave cs:
            {
                if (!ScreenRoutes.MenuScreens.Contains(_screen)) return No(RejectionReasons.Other, "not on a menu");
                if (!_saves.TryGetValue(cs.Map, out var round)) return No(RejectionReasons.Other, "no save");
                _saves.Remove(cs.Map);
                Load(() => BeginMatch(new ModeFacts(cs.Map, "Medium", "Standard", false, MapName: MapName(cs.Map)), round - 1, GameEvents.MatchStarted));
                return Ok();
            }
            case Primitive.Restart:
            {
                if (m is null || !ScreenRoutes.MatchScreens.Contains(_screen)) return No(RejectionReasons.Other, "not in a match");
                _journal.Append(GameEvents.MatchRestarted, m.Round0 + 1);
                var mode = m.Mode;
                Load(() => BeginMatch(mode, _spec.NewMatch.GameRound, null));
                return Ok();
            }
            case Primitive.QuitToMenu:
            {
                if (m is null || !ScreenRoutes.MatchScreens.Contains(_screen)) return No(RejectionReasons.Other, "not in a match");
                _journal.Append(GameEvents.MatchQuit, m.Round0 + 1);
                _match = null;
                _towers.Clear();
                TransitionTo(ScreenIds.MainMenu);
                return Ok();
            }
            case Primitive.Capture cap:
                return new Receipt(id, ReceiptStatus.Accepted,
                    Capture: new CaptureView(FrameJpeg, FrameWidth, FrameHeight, Samples(cap.SamplePoints)));
            default:
                return No(RejectionReasons.Other, "unknown primitive");
        }
    }

    private Receipt Press(string id, string path)
    {
        Pressed.Add(path);
        Receipt Ok() => new(id, ReceiptStatus.Accepted);
        Receipt No(string reason) => new(id, ReceiptStatus.Rejected, Reason: reason, Raw: path);

        if (_popup is { } popup)
        {
            var label = popup.View.Buttons.FirstOrDefault(b => UiPaths.PopupButton(b) == path);
            if (label is null) return No(RejectionReasons.Other);
            if (_spec.PopupCloseFrames > 0)
            {
                // Like the game: the popup stays up while it animates out, then closes.
                _popupClosingLeft = _spec.PopupCloseFrames;
                _afterPopupClose = () => { _popup = null; popup.OnPress?.Invoke(label); };
                return Ok();
            }
            _popup = null;
            popup.OnPress?.Invoke(label);
            return Ok();
        }
        foreach (var (kind, shop) in UiPaths.Shop)
        {
            if (shop.Screen != _screen) continue;
            var item = _spec.Shelf.FirstOrDefault(s => s.Kind == kind && UiPaths.ShopItem(kind, s.Id) == path);
            if (item is not null) { _selected = (kind, item.Id); return Ok(); }
            if (path == UiPaths.BuyButton(kind) && _selected is { } sel && sel.Kind == kind && Shelf(sel.Id) is { } it)
            {
                if (!CanBuy(it)) return No(RejectionReasons.CannotAfford);
                var price = _shelfPrice[it.Id];
                _popup = new Popup
                {
                    View = new PopupView("Purchase", $"Buy {it.Name} for {Price(price)}?", new[] { "Yes", "No" }),
                    OnPress = label => { if (label == "Yes") Buy(it, price); },
                };
                return Ok();
            }
        }
        if (_screen == ScreenIds.HeroSelect)
        {
            var hero = _spec.TowerTypes.FirstOrDefault(t => t.Kind == TowerTypeKinds.Hero && UiPaths.HeroTile(t.Id) == path);
            if (hero is not null)
            {
                if (hero.Locked) return No(RejectionReasons.Locked);
                _pendingHero = hero.Id;
                return Ok();
            }
            if (path == UiPaths.HeroConfirm && DisplayedHero is { } shown && shown != SelectedHero) { SelectedHero = shown; return Ok(); }
        }
        if (_screen == ScreenIds.Title && path == UiPaths.TitleStart)
        {
            // START: the game loads the Profile and the menus, then shows the main menu.
            Load(() => _screen = ScreenIds.MainMenu);
            return Ok();
        }
        if (_screen == ScreenIds.Victory && path == UiPaths.FreeplayButton && _match is { } vm)
        {
            vm.Freeplay = true;
            TransitionTo(ScreenIds.InMatch);
            return Ok();
        }
        if (_screen == ScreenIds.Defeat && path == UiPaths.DefeatContinueButton && _match is { } dm)
        {
            if (_mm < _spec.DefeatContinuePrice) return No(RejectionReasons.CannotAfford);
            _mm -= _spec.DefeatContinuePrice;
            dm.Lives = _spec.DefeatContinueLives;
            TransitionTo(ScreenIds.InMatch);
            return Ok();
        }
        return No(RejectionReasons.UiChanged);
    }

    private ShelfSpec? Shelf(string id) => _spec.Shelf.FirstOrDefault(s => s.Id == id);

    private bool CanBuy(ShelfSpec item) => !_ownedShelf.Contains(item.Id) && Balance(item.Kind) >= _shelfPrice[item.Id];

    private double Balance(string kind) => UiPaths.Shop[kind].Currency switch
    {
        Currencies.MonkeyMoney => _mm,
        Currencies.KnowledgePoints => _kp,
        _ => _xp,
    };

    private void Buy(ShelfSpec item, double price)
    {
        switch (UiPaths.Shop[item.Kind].Currency)
        {
            case Currencies.MonkeyMoney: _mm -= price; break;
            case Currencies.KnowledgePoints: _kp -= (int)price; break;
            default: _xp -= (long)price; break;
        }
        _ownedShelf.Add(item.Id);
        switch (item.Kind)
        {
            case PurchaseKinds.MonkeyKnowledge: _ownedKnowledge.Add(item.Id); break;
            case PurchaseKinds.Hero: _unlockedHeroes.Add(item.Id); break;
            case PurchaseKinds.TowerType: _unlockedTowers.Add(item.Id); break;
            case PurchaseKinds.Power: _powers[item.Id] = (_powers.TryGetValue(item.Id, out var n) ? n : 0) + 1; _ownedShelf.Remove(item.Id); break;
        }
    }

    private IReadOnlyList<SamplePair> Samples(int n)
    {
        var list = new List<SamplePair>();
        for (var i = 0; i < n; i++)
        {
            var x = -120 + 60 * (i % 5) + 13 * (i / 5);
            var y = -90 + 45 * ((i * i) % 5);
            // Unity screen points: bottom-left origin.
            list.Add(new SamplePair(new WorldPosition(x, y), (x + 160) / 10.0, (y + 120) / 10.0));
        }
        return list;
    }

    // ---------------- Match flow ----------------

    private MatchState NewMatchState(MatchSpec s, ModeFacts mode)
    {
        _nextMatch++;
        return new MatchState
        {
            Id = s.Id ?? $"m-{_nextMatch:0000}", Mode = mode, Cash = s.Cash, Lives = s.Lives, Round0 = s.GameRound,
            End0 = s.GameEndRound, Running = s.RoundRunning, RoundLeft = s.RoundFramesLeft ?? s.RoundFrames,
            Fast = s.FastForward, AutoStart = s.AutoStart, Spec = s,
        };
    }

    private void BeginMatch(ModeFacts mode, int round0, string? journalKind)
    {
        var s = _spec.NewMatch;
        _match = NewMatchState(new MatchSpec
        {
            Cash = s.Cash, Lives = s.Lives, GameRound = round0, GameEndRound = s.GameEndRound, RoundFrames = s.RoundFrames,
            RoundCash = s.RoundCash, LeakPerRound = s.LeakPerRound,
        }, mode);
        _towers.Clear();
        if (_hero is not null) _hero.TowerId = null;
        _screen = ScreenIds.InMatch;
        if (journalKind is not null) _journal.Append(journalKind, round0 + 1);
    }

    private void StartRound(MatchState m)
    {
        m.Running = true;
        m.RoundLeft = m.Spec.RoundFrames;
        _journal.Append(GameEvents.RoundStarted, m.Round0 + 1);
        if (m.Spec.RoundFrames <= 0) EndRound(m);
    }

    private void EndRound(MatchState m)
    {
        m.Running = false;
        var round = m.Round0 + 1;
        if (m.Spec.LeakPerRound > 0)
        {
            m.Lives = Math.Max(0, m.Lives - m.Spec.LeakPerRound);
            _journal.Append(GameEvents.Leaked, round, new JsonObject { ["layers"] = m.Spec.LeakPerRound });
        }
        if (m.Lives <= 0)
        {
            _journal.Append(GameEvents.Defeat, round);
            _screen = ScreenIds.Defeat;
            return;
        }
        m.Cash += m.Spec.RoundCash;
        _journal.Append(GameEvents.RoundEnded, round);
        m.Round0++;
        if (_hero is { TowerId: not null }) LevelUpHero(round);
        if (m.Spec.ProfileLevelUpAfterRound == round) LevelUpProfile();
        if (m.Round0 > m.End0 && !m.Freeplay)
        {
            _journal.Append(GameEvents.Victory, round);
            _screen = ScreenIds.Victory;
            return;
        }
        if (m.AutoStart) StartRound(m);
    }

    /// <summary>
    /// The Profile's level-up overlay, as the game shows it mid-Match: the Level Up page answered with
    /// Next, then the Monkey Knowledge page. The mod reports that page with the one button Continue,
    /// since the game's page has no Button (live, 58.2); the Match is paused behind both. The
    /// Knowledge Point is granted at the level-up and the page only shows it (unverified live,
    /// research 07).
    /// </summary>
    private void LevelUpProfile()
    {
        _kp++;
        _popup = new Popup
        {
            View = new PopupView(UiPaths.LevelUpPage, "Rank up!", new[] { "Next" }),
            PausesMatch = true,
            OnPress = _ => _popup = new Popup
            {
                View = new PopupView(UiPaths.KnowledgePointPage, "1 Monkey Knowledge Point!", new[] { UiPaths.TapThroughButton }),
                PausesMatch = true,
            },
        };
    }

    private void LevelUpHero(int round)
    {
        if (_hero is not { } h || h.Level >= 20) return;
        h.Level++;
        _journal.Append(GameEvents.HeroLevelled, round, new JsonObject { ["level"] = h.Level });
    }

    private void TransitionTo(string screen)
    {
        _transitionLeft = Math.Max(1, _spec.TransitionFrames);
        _afterTransition = screen;
    }

    private void Load(Action then)
    {
        _screen = ScreenIds.Loading;
        _loadingLeft = Math.Max(1, _spec.LoadFrames);
        _afterLoad = then;
    }

    // ---------------- towers ----------------

    private Tower AddTower(string type, int[] tiers, WorldPosition at, double invested)
    {
        var t = new Tower { Id = _nextTower++, Type = type, Tiers = tiers, At = at, Invested = invested };
        // A Tower bought in the Match starts an Ability cooling down only when its spec says so
        // (live, 58.2: Overclock, a third of its cooldown; per model in the game).
        foreach (var a in AbilitiesOf(t))
            t.Cooldown[a.Id] = a.CooldownSec * a.StartCooldownFraction;
        _towers[t.Id] = t;
        _journal.Append(GameEvents.TowerPlaced, (_match?.Round0 ?? 0) + 1, new JsonObject { ["tower"] = t.Id, ["type"] = type });
        return t;
    }

    private TowerTypeSpec? TypeOf(string id) => _spec.TowerTypes.FirstOrDefault(t => t.Id == id);

    /// <summary>
    /// The click on an Ability Target while the Ability's targeting mode is open. Like the game's
    /// own mode: a click on no Tower, on a Tower that is not a valid target, or at a point the game
    /// would not place at does nothing, and the mode stays open (<c>invalid_target</c>); a valid one
    /// fires the Ability and closes the mode. Beliefs, per Ability Target (research 09 §3):
    /// <list type="bullet">
    /// <item>a Tower (OverclockInput on release, DoorGunnerInput on press): one of the valid targets;</item>
    /// <item>a position through the Placement Ghost (RepositionTowerInput, DeployInput): a point a
    /// Tower could stand on (<c>CanPlaceTowerAt</c> in <c>TryPlace</c>) and, with a
    /// <see cref="AbilitySpec.RangeLimit"/>, within it of the Tower (<c>RadiusPlacementRestriction</c>
    /// or <c>DeployInput.IsPositionValid</c>); Darkshift then moves its own Tower there
    /// (<c>Darkshift.EndDarkshift</c>: <c>PositionTower</c>);</item>
    /// <item>a position by click (SelectPointInput): anywhere on the board;</item>
    /// <item>a Tower then a position (RedeployInput): a valid Tower, then a point it could stand on;
    /// <c>Redeploy.Activate</c> carries that Tower there.</item>
    /// </list>
    /// The receipt names the Tower and the point the game recorded, as GameWorld reads them back.
    /// The move is at once here; in the game Darkshift waits <c>towerSpawnDelayFrames</c> and the
    /// Redeploy heli flies over first.
    /// </summary>
    private Receipt CommitAbility(string id, int towerId, string abilityId, Primitive.Commit cm)
    {
        Receipt No(string reason, string? raw = null) => new(id, ReceiptStatus.Rejected, Reason: reason, Raw: raw);
        const string keptOpen = "the game kept its targeting mode open (not a valid target)";
        if (!_towers.TryGetValue(towerId, out var owner)) { _abilityPrime = null; return No(RejectionReasons.Other, "no such tower"); }
        var a = AbilitiesOf(owner).First(x => x.Id == abilityId);
        var gesture = AbilityInputs.Known.TryGetValue(a.InputModeOrDefault ?? "", out var input) ? input.Gesture : null;
        Tower? target = null;
        WorldPosition? point = null;
        switch (a.Target)
        {
            case AbilityTargets.Tower:
            {
                var on = cm.OnTower is int o ? _towers.GetValueOrDefault(o) : TowerUnder(cm.At);
                if (on is null || !ValidTargets(owner, a).Contains(on)) return No(RejectionReasons.InvalidTarget, keptOpen);
                target = on;
                break;
            }
            case AbilityTargets.TowerThenPosition:
            {
                var on = cm.OnTower is int o ? _towers.GetValueOrDefault(o) : null;
                if (on is null || !ValidTargets(owner, a).Contains(on)) return No(RejectionReasons.InvalidTarget, keptOpen);
                if (!CanStand(cm.At)) return No(RejectionReasons.InvalidTarget, keptOpen);
                target = on;
                point = cm.At;
                break;
            }
            default:
            {
                var ok = gesture == AbilityGestures.Place ? CanStand(cm.At) : OnBoard(cm.At);
                if (ok && a.RangeLimit is double r && Distance(owner.At, cm.At) > r) ok = false;
                if (!ok) return No(RejectionReasons.InvalidTarget, keptOpen);
                point = cm.At;
                break;
            }
        }

        owner.Cooldown[a.Id] = a.CooldownSec;
        if (a.InputModeOrDefault == "RepositionTowerInput") owner.At = point!;
        if (a.Target == AbilityTargets.TowerThenPosition) target!.At = point!;
        var data = new JsonObject { ["tower"] = owner.Id, ["ability"] = a.Id };
        if (target is not null) data["target"] = target.Id;
        if (point is not null) data["at"] = new JsonObject { ["x"] = point.X, ["y"] = point.Y };
        else if (target is null) data["at"] = new JsonObject { ["x"] = cm.At.X, ["y"] = cm.At.Y };
        _journal.Append(GameEvents.AbilityCast, _match!.Round0 + 1, data);
        _abilityPrime = null;
        return a.ReadBack ? new Receipt(id, ReceiptStatus.Accepted, target?.Id, At: point) : new Receipt(id, ReceiptStatus.Accepted);
    }

    /// <summary>
    /// The click that commits a primed Power, as the game's own input judges it (research 10 §2-3,
    /// a static read of 58.2; the live run of research 10 §5 refused every Power through the mod's
    /// old commit, so none of this is proven live yet). Beliefs, per input class (<see cref="PowerInputs"/>):
    /// <list type="bullet">
    /// <item>instant (Monkey Boost, Cash Drop, Dart Time): the <c>CursorUp</c> power branch uses it
    /// wherever the click is;</item>
    /// <item>track (Road Spikes, Glue Trap, MOAB Mine): only on the Track (<c>TrackPower.CheckLocation</c>);
    /// it places a projectile, not a Tower, and the point it took is not read back;</item>
    /// <item>placement (Energising Totem): only where a Tower could stand (<c>CanPlaceTowerAt</c> in
    /// <c>TryPlace</c>); it places a new Tower there, read back as the receipt's Tower and point.</item>
    /// </list>
    /// A refused click keeps the power mode open, as the game does, and uses nothing. The Profile
    /// loses one only through <c>PowersMenu.PowerUseSuccess</c>, which skips <c>Btd6Player.ConsumePower</c>
    /// when the menu's <c>dontUsePlayerInventory</c> flag is set (research 10 §2.4, Medium): this belief
    /// takes Sandbox to be such a mode, so a Sandbox use leaves the owned count as it was.
    /// </summary>
    private Receipt CommitPower(string id, string power, Primitive.Commit cm)
    {
        Receipt No(string reason, string raw) => new(id, ReceiptStatus.Rejected, Reason: reason, Raw: raw);
        Tower? placed = null;
        var spec = _spec.Powers.FirstOrDefault(p => p.Id == power);
        // CheckAndConsumePower, after the location check: the Match's own count of the Power.
        string? NoneLeft() => spec?.MatchLeft is <= 0 ? "the Match's own count of the Power has none left, so the game kept its power mode open" : null;
        switch (PowerInputs.ClassOf(power))
        {
            case PowerInputClasses.Instant:
                if (NoneLeft() is { } instantWhy) return No(RejectionReasons.Other, instantWhy);
                break;
            case PowerInputClasses.Track:
                if (!OnTrack(cm.At)) return No(RejectionReasons.InvalidPlacement, "not a point on the Track, so the game kept its power mode open");
                if (NoneLeft() is { } trackWhy) return No(RejectionReasons.Other, trackWhy);
                break;
            case PowerInputClasses.Placement:
                if (!CanStand(cm.At)) return No(RejectionReasons.InvalidPlacement, "it cannot stand there, so the game kept its placement mode open");
                var stands = _spec.PlacementSnap is { } grid and > 0
                    ? new WorldPosition(Math.Round(cm.At.X / grid) * grid, Math.Round(cm.At.Y / grid) * grid)
                    : cm.At;
                placed = AddTower(spec?.Tower ?? power, new int[3], stands, 0);
                break;
            default:
                return No(RejectionReasons.Other, PowerInputs.UnknownClass);
        }
        if (spec?.MatchLeft is int left) spec.MatchLeft = left - 1;
        if (_match!.Mode.Mode != SandboxMode) _powers[power]--;
        _prime = null;
        return placed is null ? new Receipt(id, ReceiptStatus.Accepted) : new Receipt(id, ReceiptStatus.Accepted, placed.Id, At: placed.At);
    }

    private const string SandboxMode = "Sandbox";

    private bool OnTrack(WorldPosition at) =>
        _spec.Track.Any(r => at.X >= Math.Min(r.X1, r.X2) && at.X <= Math.Max(r.X1, r.X2)
                          && at.Y >= Math.Min(r.Y1, r.Y2) && at.Y <= Math.Max(r.Y1, r.Y2));

    private static double Distance(WorldPosition a, WorldPosition b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    /// <summary>
    /// The Tower a click at this spot selects: the nearest within <see cref="SelectionRadius"/>.
    /// </summary>
    private Tower? TowerUnder(WorldPosition at) => _towers.Values
        .Select(t => (t, d: Math.Sqrt(Math.Pow(t.At.X - at.X, 2) + Math.Pow(t.At.Y - at.Y, 2))))
        .Where(x => x.d <= SelectionRadius).OrderBy(x => x.d).Select(x => x.t).FirstOrDefault();

    /// <summary>
    /// How far from a Tower a click still selects it, in board units. UNVERIFIED: a belief standing
    /// in for the constant the game passes to <c>GetSelection</c>.
    /// </summary>
    private const double SelectionRadius = 8;

    private static bool OnBoard(WorldPosition at) =>
        Math.Abs(at.X) <= PlacementAdvisor.HalfWidth && Math.Abs(at.Y) <= PlacementAdvisor.HalfHeight;

    /// <summary>
    /// The belief about the game's valid targets for a Tower Ability Target: every Tower in the
    /// Match except Paragons, the banned Tower Types, Towers above <see cref="AbilitySpec.MaxTargetTier"/>,
    /// and the owner when <see cref="AbilitySpec.ExcludesOwner"/>. Overclock keeps its owner
    /// (research 09 §4: <c>TapTowerAbilityBehavior.IsBanned</c> never reads it outside Paragon mode).
    /// </summary>
    private IEnumerable<Tower> ValidTargets(Tower owner, AbilitySpec a) =>
        _towers.Values.Where(t => t.ParagonDegree is null && !a.BannedTargetTypes.Contains(t.Type)
                                  && !(a.ExcludesOwner && t.Id == owner.Id)
                                  && !(a.MaxTargetTier is int max && t.Tiers.Any(x => x > max)))
            .OrderBy(t => t.Id);

    private IEnumerable<AbilitySpec> AbilitiesOf(Tower t) => TypeOf(t.Type)?.Abilities ?? Enumerable.Empty<AbilitySpec>();

    private static string Tiers(Tower t) => UpgradePlanner.Format(t.Tiers);

    private double? NextPrice(Tower t, int path)
    {
        var up = TypeOf(t.Type)?.Upgrades;
        if (up is null || path >= up.Length || t.Tiers[path] >= 5 || t.Tiers[path] >= up[path].Length) return null;
        return up[path][t.Tiers[path]];
    }

    /// <summary>The game's crosspath rule, mimicked: at most two paths upgraded, at most one past Tier 2.</summary>
    private string? Blocked(Tower t, int path)
    {
        if (t.ParagonDegree is not null || t.Tiers[path] >= 5) return RejectionReasons.TierBlocked;
        var next = (int[])t.Tiers.Clone();
        next[path]++;
        if (next.Count(x => x > 0) > 2 || next.Count(x => x > 2) > 1) return RejectionReasons.TierBlocked;
        // Like the game (live, 58.2): one Tier 5 per Upgrade Path per Tower Type per Match, reported
        // the same as a Profile lock (IsUpgradeLocked), or as blocked when the spec says so.
        if (next[path] == 5 && _towers.Values.Any(o => o.Id != t.Id && o.Type == t.Type && o.Tiers[path] == 5))
            return _spec.Tier5TakenReason;
        return null;
    }

    private double SellValue(Tower t) => Math.Floor(t.Invested * _spec.SellRate);

    // ---------------- Probe ----------------

    /// <summary>
    /// What GameWorld degrades whatever the build, with its reasons: the skin buttons are not pinned
    /// live (research 07, "The hero select Screen"), position and tower-then-position Ability
    /// Targets have not run live or are not mapped, and no Power input class has run live
    /// (research 10). A spec's <c>degraded</c> adds to these, and its
    /// <c>enabled</c> turns them on.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> DefaultDegraded = new Dictionary<string, string>
    {
        [CapabilityNames.HeroSkin] = "the hero select Screen's skin buttons are not pinned from a primary source or a live run; research 07, Menu names",
        [CapabilityNames.PrimeAbility(AbilityTargets.Other)] = AbilityTargets.OtherUnmapped,
        [CapabilityNames.PrimePower(PowerInputClasses.Other)] = PowerInputs.OtherUnmapped,
    }.Concat(AbilityInputs.UnprovenCapabilities()).Concat(PowerInputs.UnprovenCapabilities())
     .ToDictionary(kv => kv.Key, kv => kv.Value);

    public Capabilities Probe() => new(DefaultDegraded.Where(kv => !_spec.Enabled.Contains(kv.Key))
        .Concat(_spec.Degraded.Where(kv => !DefaultDegraded.ContainsKey(kv.Key)))
        .ToDictionary(kv => kv.Key, kv => CapabilityStatus.Degraded(kv.Value)));

    // ---------------- scenario world operations ----------------

    /// <summary>
    /// Changes the world between calls, as the game or the player would: <c>{"op": "setCash", "value": 110}</c>,
    /// setLives, setShelfPrice {id, price}, setDefeatContinuePrice, setFlaggable, setPopup {popup}, clearPopup, setScreen,
    /// appendEvent {kind, round}.
    /// </summary>
    public void Apply(JsonObject op)
    {
        op = (JsonObject)JsonNode.Parse(op.ToJsonString())!; // values typed as JSON numbers, whatever built them
        switch ((string?)op["op"])
        {
            case "setCash": _match!.Cash = (double)op["value"]!; break;
            case "setLives": _match!.Lives = (int)op["value"]!; break;
            case "setShelfPrice": _shelfPrice[(string)op["id"]!] = (double)op["price"]!; break;
            case "setDefeatContinuePrice": _spec.DefeatContinuePrice = (double)op["value"]!; break;
            case "setFlaggable": if (_match is not null) _match.Mode = _match.Mode with { Flaggable = (bool)op["value"]! }; break;
            case "setPopup":
                _popup = new Popup { View = System.Text.Json.JsonSerializer.Deserialize<PopupView>(op["popup"]!.ToJsonString(), WorldSpec.Json)! };
                break;
            case "clearPopup": _popup = null; break;
            case "setScreen": _screen = (string)op["value"]!; break;
            case "appendEvent": _journal.Append((string)op["kind"]!, (int?)op["round"]); break;
            default: throw new ArgumentException($"Unknown world op {op["op"]}");
        }
    }
}
