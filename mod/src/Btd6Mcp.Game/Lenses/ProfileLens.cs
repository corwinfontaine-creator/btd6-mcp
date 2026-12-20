using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Models.Profile;

namespace Btd6Mcp.Game.World;

/// <summary>
/// The <c>profile</c> and <c>inventory</c> lenses. Read only: nothing in this mod writes the
/// Profile (ADR 0004). Every read is guarded on the Profile being loaded, because the title
/// screen has a player object without data and IsAccountFlagged throws there (research 07).
/// </summary>
public sealed partial class GameWorld
{
    private static IEnumerable<CapabilitySpec> ProfileNeeds()
    {
        yield return Spec(ProbeRunner.Lens(Lenses.Profile),
            Need.Of<ProfileModel>(nameof(ProfileModel.monkeyMoney)),
            Need.Of<ProfileModel>(nameof(ProfileModel.KnowledgePoints)),
            Need.Of<ProfileModel>(nameof(ProfileModel.xp)),
            Need.Of<ProfileModel>(nameof(ProfileModel.acquiredKnowledge)),
            Need.Of<ProfileModel>(nameof(ProfileModel.unlockedTowers)),
            Need.Of<ProfileModel>(nameof(ProfileModel.unlockedHeroes)));
        // The Selected Hero's tower id, probed on its own: without it only selectedHero is lost.
        yield return Spec(CapabilityNames.SelectedHero,
            Need.Of<ProfileModel>(nameof(ProfileModel.primaryHero)));
        yield return Spec(ProbeRunner.Lens(Lenses.Inventory),
            Need.Of<ProfileModel>(nameof(ProfileModel.powersData)),
            Need.Of<ProfileModel>(nameof(ProfileModel.instaTowers)),
            Need.Of<PowerData>(nameof(PowerData.Quantity)),
            Need.Of<InstaTowerModel>(nameof(InstaTowerModel.Quantity)),
            Need.Of<InstaTowerModel>(nameof(InstaTowerModel.tiers)));
    }

    private ProfileView? ReadProfile()
    {
        var profile = GameAccess.Profile;
        if (profile == null) return null;
        return new ProfileView(
            MonkeyMoney: Math.Floor(profile.monkeyMoney.Value),
            KnowledgePoints: profile.KnowledgePoints,
            Xp: profile.xp == null ? null : (long)profile.xp.Value,
            OwnedKnowledge: Strings(profile.acquiredKnowledge),
            UnlockedTowers: Strings(profile.unlockedTowers),
            UnlockedHeroes: Strings(profile.unlockedHeroes),
            AccountFlagged: GameAccess.AccountFlagged ?? false,
            SelectedHero: _capabilities.IsOk(CapabilityNames.SelectedHero) ? ReadSelectedHero(profile) : null);
    }

    /// <summary>
    /// Its own method, so that a game build without <c>primaryHero</c> fails only here, never JIT-compiled
    /// because Probe degraded it, and ReadProfile still runs.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? ReadSelectedHero(ProfileModel profile) =>
        string.IsNullOrEmpty(profile.primaryHero) ? null : profile.primaryHero;

    private InventoryView? ReadInventory()
    {
        var profile = GameAccess.Profile;
        if (profile == null) return null;

        var powers = new List<OwnedPower>();
        if (profile.powersData != null)
            foreach (var entry in profile.powersData)
            {
                var count = entry.Value == null ? 0 : entry.Value.Quantity;
                if (count > 0) powers.Add(new OwnedPower(entry.Key, count));
            }

        var instas = new List<OwnedInsta>();
        if (profile.instaTowers != null)
            foreach (var entry in profile.instaTowers)
            {
                if (entry.Value == null) continue;
                foreach (var insta in entry.Value)
                {
                    if (insta == null || insta.Quantity <= 0) continue;
                    instas.Add(new OwnedInsta(entry.Key, TiersText(insta.tiers), insta.Quantity));
                }
            }

        return new InventoryView(powers, instas);
    }

    internal static string TiersText(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>? tiers)
    {
        int T(int i) => tiers != null && tiers.Length > i ? tiers[i] : 0;
        return string.Create(CultureInfo.InvariantCulture, $"{T(0)}-{T(1)}-{T(2)}");
    }

    private static List<string> Strings(Il2CppSystem.Collections.Generic.HashSet<string>? set)
    {
        var result = new List<string>();
        if (set == null) return result;
        foreach (var s in set)
            if (!string.IsNullOrEmpty(s)) result.Add(s);
        result.Sort(StringComparer.Ordinal);
        return result;
    }
}
