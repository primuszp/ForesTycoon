#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
namespace ForesTycoon.Editor.Core;

/// <summary>One result of "Keresés mindenben": what it is called, what kind it is, and where it opens.</summary>
internal sealed record SearchHit(string Label, string Kind, string Target);

internal static class EditorSearch
{
    /// <summary>
    /// Hits whose label holds the query, ignoring case and accents: the label itself first, then one starting with it, then one with a word
    /// starting with it, then any other; the source order within each.
    /// </summary>
    internal static IReadOnlyList<SearchHit> Find(string query, IEnumerable<SearchHit> all, int limit = 12)
    {
        string q = Plain(query).Trim();
        if (q.Length == 0) return Array.Empty<SearchHit>();
        return all.Select((hit, index) => (hit, index, rank: Rank(Plain(hit.Label), q))).Where(x => x.rank >= 0)
            .OrderBy(x => x.rank).ThenBy(x => x.index).Take(limit).Select(x => x.hit).ToList();
    }

    private static int Rank(string label, string q)
    {
        int at = label.IndexOf(q, StringComparison.Ordinal);
        if (at < 0) return -1;
        if (at == 0) return label.Length == q.Length ? 0 : 1;
        for (; at > 0; at = label.IndexOf(q, at + 1, StringComparison.Ordinal))
            if (!char.IsLetterOrDigit(label[at - 1])) return 2;
        return 3;
    }

    /// <summary>Lower case without accents: "Fák" and "fak" read the same.</summary>
    internal static string Plain(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(char.ToLowerInvariant(c));
        return builder.ToString();
    }
}
