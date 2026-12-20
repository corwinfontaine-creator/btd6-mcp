using System.Collections.Generic;

namespace Btd6Mcp.Core.Contract;

/// <summary>
/// The closed set of envelope error codes (design §2.3). A new code is a protocol minor bump.
/// </summary>
public static class ErrorCodes
{
    public const string WrongScreen = "wrong_screen";
    public const string NotSettled = "not_settled";
    public const string UnexpectedPopup = "unexpected_popup";
    public const string Busy = "busy";
    public const string RefusedFlaggableMode = "refused_flaggable_mode";
    public const string UnknownName = "unknown_name";
    public const string RejectedByGame = "rejected_by_game";
    public const string ConfirmationRequired = "confirmation_required";
    public const string QuoteExpired = "quote_expired";
    public const string PriceChanged = "price_changed";
    public const string SaveExists = "save_exists";
    public const string Unsupported = "unsupported";
    public const string WaitTimeout = "wait_timeout";
    public const string Cancelled = "cancelled";
    public const string GameException = "game_exception";

    public static readonly IReadOnlyList<string> All = new[]
    {
        WrongScreen, NotSettled, UnexpectedPopup, Busy, RefusedFlaggableMode, UnknownName,
        RejectedByGame, ConfirmationRequired, QuoteExpired, PriceChanged, SaveExists,
        Unsupported, WaitTimeout, Cancelled, GameException,
    };
}

/// <summary>
/// Transport and protocol failures (design §2.1). These travel as HTTP status codes with an
/// <see cref="ErrorBody"/> as the body, never inside a 200 envelope.
/// </summary>
public static class TransportErrors
{
    public const string Unauthorized = "unauthorized";          // 401
    public const string BadRequest = "bad_request";             // 400, details carry JSON pointers
    public const string UnknownPlan = "unknown_plan";           // 404
    public const string ProtocolMismatch = "protocol_mismatch"; // 426
    public const string Internal = "internal";                  // 500
}

/// <summary><c>rejected_by_game.details.reason</c>: why the game's own check said no.</summary>
public static class RejectionReasons
{
    public const string CannotAfford = "cannot_afford";
    public const string InvalidPlacement = "invalid_placement";
    public const string Locked = "locked";
    public const string NotReady = "not_ready";
    public const string NoneOwned = "none_owned";
    public const string TowerLimit = "tower_limit";
    public const string TierBlocked = "tier_blocked";

    /// <summary>Another Tower of the same Tower Type already holds Tier 5 on that Upgrade Path in this Match.</summary>
    public const string Tier5Taken = "tier5_taken";
    /// <summary>
    /// The game kept an Ability's targeting mode open after the click: not a valid Ability Target,
    /// or nothing there to target.
    /// </summary>
    public const string InvalidTarget = "invalid_target";
    public const string UiChanged = "ui_changed";
    public const string Other = "other";
}

/// <summary><c>cancelled.details.reason</c>.</summary>
public static class CancelReasons
{
    public const string MatchRestarted = "match_restarted";
    public const string MatchQuit = "match_quit";
    public const string ModRestarted = "mod_restarted";
    public const string Client = "client";
}
