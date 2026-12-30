namespace Cognify.Learning;

/// <summary>
/// FEATURES 21 + 22 — input repair. Two independent skills:
///
/// <list type="bullet">
/// <item><description><see cref="FoldTypos"/> maps unknown input tokens
/// (≥ 5 chars) to a known vocabulary neighbor at Damerau-Levenshtein
/// distance ≤ 1 — "helo" still finds the greeting arc. One character of
/// noise no longer breaks retrieval.</description></item>
/// <item><description><see cref="TryExplainMorphology"/> decomposes an
/// unknown word into known morphemes (un + happy) and answers from the
/// parts when the whole is unknown: "unhappy means not happy".</description></item>
/// </list>
/// </summary>
public static class InputRepair
{
    // ---- FEATURE 21: typo tolerance -------------------------------------

    /// <summary>Folds unknown tokens (≥ 5 chars) to a known neighbor at
    /// edit distance ≤ 1. Known words pass through untouched; tokens with
    /// NO neighbor stay as-is (never invents words).</summary>
    private static readonly Dictionary<string, string> Abbreviations = new(StringComparer.Ordinal)
    {
        ["btw"] = "by the way", ["fyi"] = "for your information",
        ["asap"] = "as soon as possible", ["idk"] = "I don't know",
        ["tbh"] = "to be honest", ["imho"] = "in my opinion",
        ["omg"] = "oh my goodness", ["brb"] = "be right back",
    };

    /// <summary>FEATURE 66: expand common chat abbreviations before understanding.</summary>
    public static string ExpandAbbreviations(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var parts = text.Split(' ');
        for (var i = 0; i < parts.Length; i++)
        {
            var bare = parts[i].Trim(',', '.', '!', '?').ToLowerInvariant();
            if (Abbreviations.TryGetValue(bare, out var full))
                parts[i] = parts[i].ToLowerInvariant().Replace(bare, full);
        }
        return string.Join(' ', parts);
    }

    public static string FoldTypos(string text, ISet<string> known)
    {
        if (string.IsNullOrWhiteSpace(text) || known.Count == 0) return text;
        var tokens = text.Split(' ');
        for (int i = 0; i < tokens.Length; i++)
        {
            var raw = tokens[i].Trim(',', '.', '!', '?', '"', '\'', ';', ':');
            if (raw.Length < 4 || known.Contains(raw.ToLowerInvariant())) continue;
            string? best = null;
            foreach (var word in known)
            {
                if (Math.Abs(word.Length - raw.Length) > 1) continue;
                if (DamerauLevenshtein(raw.ToLowerInvariant(), word) <= 1 &&
                    (best is null || word.Length < best.Length))
                    best = word;
            }
            if (best is not null)
                tokens[i] = tokens[i].Replace(raw, PreserveCase(raw, best));
        }
        return string.Join(' ', tokens);
    }

    // Case preservation: "Helo" → "Hello", "helo" → "hello".
    private static string PreserveCase(string raw, string folded)
    {
        if (raw.Length == 0) return folded;
        if (char.IsUpper(raw[0]))
            return char.ToUpperInvariant(folded[0]) + folded[1..];
        return folded;
    }

    /// <summary>Damerau-Levenshtein distance (insert, delete, substitute,
    /// transpose) — small strings only, by design.</summary>
    public static int DamerauLevenshtein(string a, string b)
    {
        int n = a.Length, m = b.Length;
        var d = new int[n + 1, m + 1];
        for (int i = 0; i <= n; i++) d[i, 0] = i;
        for (int j = 0; j <= m; j++) d[0, j] = j;
        for (int i = 1; i <= n; i++)
        {
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(
                    Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        }
        return d[n, m];
    }

    // ---- FEATURE 22: morphology ------------------------------------------

    private static readonly (string Prefix, string Gloss)[] Prefixes =
        { ("un", "not"), ("dis", "not"), ("non", "not"), ("re", "again"), ("mis", "wrongly") };

    private static readonly (string Suffix, string Gloss)[] Suffixes =
        { ("ness", "the state of being"), ("less", "without"), ("ful", "full of"),
          ("ly", "in a ... way"), ("er", "one who"), ("ing", "the act of") };

    /// <summary>
    /// When the mind does not know the whole word but knows a morpheme,
    /// it answers from the parts: "unhappy means not happy". Returns null
    /// when nothing decomposes — the mind never fabricates.
    /// </summary>
    public static string? TryExplainMorphology(string word,
        Func<string, string?> meaningOf)
    {
        if (word.Length < 5) return null;
        var lower = word.ToLowerInvariant();

        // Single morpheme: prefix or suffix alone.
        foreach (var (prefix, gloss) in Prefixes)
        {
            if (!lower.StartsWith(prefix) || lower.Length - prefix.Length < 3) continue;
            var stem = lower[prefix.Length..];
            var stemMeaning = meaningOf(stem);
            if (stemMeaning is not null)
                return $"{lower} means {gloss} {stemMeaning}";
        }
        foreach (var (suffix, gloss) in Suffixes)
        {
            if (!lower.EndsWith(suffix) || lower.Length - suffix.Length < 3) continue;
            var stem = lower[..^suffix.Length];
            var stemMeaning = meaningOf(stem);
            if (stemMeaning is not null)
                return $"{lower} means {gloss} ({stemMeaning})";
        }
        // BOTH morphemes: "unhappiness" = un + happy + ness.
        foreach (var (prefix, pGloss) in Prefixes)
        {
            if (!lower.StartsWith(prefix)) continue;
            var head = lower[prefix.Length..];
            foreach (var (suffix, sGloss) in Suffixes)
            {
                if (!head.EndsWith(suffix) || head.Length - suffix.Length < 3) continue;
                var core = head[..^suffix.Length];
                var coreMeaning = meaningOf(core);
                if (coreMeaning is null) continue;
                return $"{lower} means {pGloss} {sGloss} ({coreMeaning})";
            }
        }
        return null;
    }
}
