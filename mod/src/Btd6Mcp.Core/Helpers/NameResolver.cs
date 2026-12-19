using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Helpers;

/// <summary>The outcome of <see cref="NameResolver.Resolve"/>.</summary>
public abstract record NameMatch
{
    private NameMatch() { }

    /// <summary>The input is an entry's id or display name, up to case, spaces and punctuation.</summary>
    public sealed record Exact(string Id) : NameMatch;

    /// <summary>The input is part of exactly one entry's id or display name.</summary>
    public sealed record Unique(string Id) : NameMatch;

    public sealed record Ambiguous(IReadOnlyList<string> Ids) : NameMatch;

    /// <summary>Nothing matched; the closest ids by edit distance.</summary>
    public sealed record Unknown(IReadOnlyList<string> Suggestions) : NameMatch;
}

/// <summary>
/// Resolves what Claude typed ("dart", "Monkey Meadow", "ninja-monkey") to a game id, against
/// names read live from the game (ADR 0006): never against a table in the repo.
/// </summary>
public static class NameResolver
{
    public static NameMatch Resolve(string input, IReadOnlyList<NameEntry> entries)
    {
        var q = Fold(input);
        if (q.Length == 0) return new NameMatch.Unknown(Closest(q, entries));

        var exact = entries.Where(e => Fold(e.Id) == q || Fold(e.Display) == q).Select(e => e.Id).Distinct().ToList();
        if (exact.Count == 1) return new NameMatch.Exact(exact[0]);
        if (exact.Count > 1) return new NameMatch.Ambiguous(exact);

        var prefix = entries.Where(e => Fold(e.Id).StartsWith(q, StringComparison.Ordinal)
                                     || Fold(e.Display).StartsWith(q, StringComparison.Ordinal))
                            .Select(e => e.Id).Distinct().ToList();
        if (prefix.Count == 1) return new NameMatch.Unique(prefix[0]);
        if (prefix.Count > 1) return new NameMatch.Ambiguous(prefix);

        var contains = entries.Where(e => Fold(e.Id).Contains(q, StringComparison.Ordinal)
                                       || Fold(e.Display).Contains(q, StringComparison.Ordinal))
                              .Select(e => e.Id).Distinct().ToList();
        if (contains.Count == 1) return new NameMatch.Unique(contains[0]);
        if (contains.Count > 1) return new NameMatch.Ambiguous(contains);

        return new NameMatch.Unknown(Closest(q, entries));
    }

    /// <summary>Lower case, letters and digits only.</summary>
    public static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private static IReadOnlyList<string> Closest(string q, IReadOnlyList<NameEntry> entries) =>
        entries.Select(e => (e.Id, D: Math.Min(Distance(q, Fold(e.Id)), Distance(q, Fold(e.Display)))))
               .OrderBy(x => x.D).ThenBy(x => x.Id, StringComparer.Ordinal)
               .Take(3).Select(x => x.Id).ToList();

    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}
