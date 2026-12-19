namespace Btd6Mcp.Core.Contract;

/// <summary>
/// Phase 1 of a Purchase: what it would cost. Bound to the item and price, single use,
/// 120 s expiry (PurchaseDesk). Carried in <c>confirmation_required.details.quote</c>.
/// </summary>
/// <param name="Currency">One of <see cref="Currencies"/>.</param>
public sealed record Quote(
    string QuoteId,
    string Item,
    double Price,
    string Currency,
    double Balance,
    double BalanceAfter,
    int ExpiresInSec);

/// <summary>Values of <see cref="Quote.Currency"/>.</summary>
public static class Currencies
{
    public const string MonkeyMoney = "MonkeyMoney";
    public const string KnowledgePoints = "KnowledgePoints";
    public const string TowerXp = "TowerXp";
}
