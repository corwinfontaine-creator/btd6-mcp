namespace Btd6Mcp.Core.Contract;

/// <summary>
/// One Player Path input, the only thing <c>IGameWorld.Actuate</c> accepts (design §1.1).
///
/// A closed set: the constructor is private, so every primitive is one of the nested sealed
/// records below. There is deliberately no primitive for AddCash, SetCash, SetHealth, SetRound,
/// SpawnBloons, powerManager.Activate, ContinueFromCheckpoint, a cost override or ignore*Checks
/// (ADR 0004, research README §5). A Plan cannot express a cheat.
/// </summary>
public abstract record Primitive
{
    private Primitive() { }

    /// <summary>
    /// True when this primitive changes the Match or the Profile (an Action). GatedWorld refuses
    /// these in a Flaggable Mode. Capture and CancelPrime are not Actions.
    /// </summary>
    public virtual bool IsAction => true;

    /// <summary>Place a Tower (or the selected Hero): <c>CreateTowerAt</c> with checks on and no cost override.</summary>
    public sealed record Place(string TowerType, WorldPosition At) : Primitive;

    /// <summary>Buy the next Tier on one Upgrade Path. <paramref name="Path"/>: 0 top, 1 middle, 2 bottom.</summary>
    public sealed record Upgrade(int TowerId, int Path) : Primitive;

    /// <summary>Make the Tower a Paragon through the game's own upgrade.</summary>
    public sealed record UpgradeParagon(int TowerId) : Primitive;

    public sealed record Sell(int TowerId) : Primitive;

    public sealed record SetTargeting(int TowerId, string Targeting) : Primitive;

    public sealed record SetTargetPoint(int TowerId, WorldPosition At) : Primitive;

    /// <summary>Press an Ability that needs no Ability Target: the press fires it.</summary>
    public sealed record ActivateAbility(int TowerId, string Ability) : Primitive;

    /// <summary>
    /// Press an Ability that needs an Ability Target, through its own button: the game opens its
    /// targeting input mode, and a <see cref="Commit"/> is the player's click on the target.
    /// <paramref name="Target"/> is the Ability Target the tower lens reported (<see cref="AbilityTargets"/>);
    /// the game world re-derives it and refuses <c>ui_changed</c> when it differs.
    /// </summary>
    public sealed record PrimeAbility(int TowerId, string Ability, string Target) : Primitive;

    /// <summary>Press a Hero Panel control the <c>hero</c> lens listed.</summary>
    public sealed record PanelControl(int TowerId, string Control, WorldPosition? At = null) : Primitive;

    /// <summary>Enter the game's own input mode for an owned item. <paramref name="Kind"/>: one of <see cref="PrimeKinds"/>.</summary>
    public sealed record Prime(string Kind, string Item) : Primitive;

    /// <summary>
    /// Commit the open prime at a World Position, optionally onto a Tower: the player's click. For a
    /// primed Ability it is the click on its Ability Target, and the receipt's TowerId is the target.
    /// </summary>
    public sealed record Commit(WorldPosition At, int? OnTower = null) : Primitive;

    /// <summary>Leave an open prime without using the item.</summary>
    public sealed record CancelPrime : Primitive
    {
        public override bool IsAction => false;
    }

    public sealed record StartRound : Primitive;

    public sealed record SetFastForward(bool On) : Primitive;

    public sealed record SetAutoStart(bool On) : Primitive;

    public sealed record OpenMenu(string Name) : Primitive;

    /// <summary>
    /// Close every open menu back to the main menu, the way the game's own navigation does
    /// (<c>MenuManager.CloseAllMenus</c>; a menu stuck opening is force-closed first). Menu Plans use it
    /// to undo an <see cref="OpenMenu"/> that never settled. Not an Action: it changes neither the
    /// Match nor the Profile, so it also runs where Actions are refused.
    /// </summary>
    public sealed record CloseMenus : Primitive
    {
        public override bool IsAction => false;
    }

    /// <summary>Press a UI button by GameObject path (Purchases, some Hero Panel controls, popups).</summary>
    public sealed record PressButton(string UiPath) : Primitive;

    public sealed record LoadMatch(string Map, string Difficulty, string Mode) : Primitive;

    public sealed record ContinueSave(string Map) : Primitive;

    public sealed record Restart : Primitive;

    public sealed record QuitToMenu : Primitive;

    /// <summary>
    /// Capture the frame at end of frame as JPEG, with <paramref name="SamplePoints"/> World Position
    /// to pixel pairs for AffineFit (ADR 0008). Not an Action.
    /// </summary>
    public sealed record Capture(int SamplePoints) : Primitive
    {
        public override bool IsAction => false;
    }
}

/// <summary>Values of <see cref="Primitive.Prime.Kind"/>.</summary>
public static class PrimeKinds
{
    public const string Power = "power";
    public const string Insta = "insta";
    public const string ShopItem = "shop_item";
}
