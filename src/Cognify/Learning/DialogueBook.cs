namespace Cognify.Learning;

using System.Text.RegularExpressions;

/// <summary>
/// The mind's book of trained DIALOGUE EXEMPLARS — (user utterance → reply)
/// pairs it can retrieve verbatim at reply time. This is the "trained on a
/// dataset, so it knows how to respond to Hello / How are you" mechanism:
/// the response composer asks the book for the best match to what the user
/// just said, and when one matches well enough, the trained reply becomes a
/// first-class response candidate (it can even WIN deliberation) instead of
/// the tiny model having to re-derive a greeting from word statistics.
///
/// Matching is deliberately fuzzy — normalized tokens (lowercased,
/// punctuation-stripped) scored by Jaccard overlap with a lead bonus for the
/// sentence opener, because greetings differ in exactly the words a tiny
/// corpus cannot cover ("hey how's it going" vs "how is it going"). The
/// language models stay the fallback for everything the book has not seen.
/// </summary>
public sealed class DialogueBook
{
    /// <summary>One trained pair and where it came from.</summary>
    public sealed class Entry
    {
        /// <summary>The user utterance, normalized for matching.</summary>
        public string User { get; init; } = "";
        /// <summary>The reply the mind was trained to give.</summary>
        public string Reply { get; init; } = "";
        /// <summary>Where the pair came from ("corpus", "dialogue", "taught").</summary>
        public string Source { get; init; } = "";
        /// <summary>Normalized token set of the user utterance (matching key).</summary>
        public HashSet<string> Tokens { get; init; } = new(StringComparer.Ordinal);
    }

    /// <summary>Minimum Jaccard score for a match to be offered (0..1).</summary>
    public const double DefaultMinScore = 0.5;

    private readonly object _gate = new();
    private readonly List<Entry> _entries = [];

    // Synonym fold table (word → synonym, both directions) — tokens are
    // canonicalized through it at MATCH time, so "hi there" and "hello
    // there" score as the same utterance even though neither entry was
    // trained with the other's wording. Set from the mind's #synonym
    // pairs; retroactively affects already-stored entries.
    private IReadOnlyDictionary<string, string> _synonyms =
        new Dictionary<string, string>();

    /// <summary>Sets the synonym fold table used during matching.</summary>
    public void SetSynonyms(IReadOnlyDictionary<string, string>? synonyms) =>
        _synonyms = synonyms ?? new Dictionary<string, string>();

    /// <summary>How many exemplars the book holds.</summary>
    public int Count { get { lock (_gate) return _entries.Count; } }

    /// <summary>Every stored pair, oldest first.</summary>
    public IReadOnlyList<(string User, string Reply, string Source)> All()
    {
        lock (_gate) return [.. _entries.Select(e => (e.User, e.Reply, e.Source))];
    }

    /// <summary>
    /// Trains one exemplar. Empty or single-token-normalized inputs are
    /// ignored (they would match everything); duplicate pairs are ignored.
    /// Returns true when the pair was new.
    /// </summary>
    public bool Add(string user, string reply, string source = "dialogue")
    {
        var norm = Normalize(user);
        if (norm.Length == 0 || string.IsNullOrWhiteSpace(reply)) return false;
        var tokens = TokensOf(norm);
        if (tokens.Count == 0) return false;

        lock (_gate)
        {
            foreach (var e in _entries)
                if (e.User == norm && e.Reply == reply.Trim())
                    return false;
            _entries.Add(new Entry
            {
                User = norm,
                Reply = reply.Trim(),
                Source = source,
                Tokens = tokens,
            });
            return true;
        }
    }

    /// <summary>
    /// The best matching trained reply for <paramref name="input"/>, or null
    /// when nothing reaches <paramref name="minScore"/>. Scoring: Jaccard
    /// overlap of normalized tokens, plus a small bonus when both sides open
    /// with the same word (greetings lead with the greeting). Ties prefer
    /// the EARLIEST trained pair (the corpus's canonical reply).
    /// </summary>
    public (string Reply, double Score)? BestMatch(string input, double minScore = DefaultMinScore)
    {
        var norm = Normalize(input);
        var tokens = TokensOf(norm);
        if (tokens.Count == 0) return null;
        var first = tokens.FirstOrDefault();

        lock (_gate)
        {
            var query = Fold(tokens);
            (string, double) best = ("", 0);
            foreach (var e in _entries)
            {
                double score = Jaccard(query, Fold(e.Tokens));
                if (first.Length > 0 && e.Tokens.Contains(first) && e.Tokens.Count > 0)
                    score = Math.Min(1.0, score + 0.1);   // same-opener bonus
                if (score > best.Item2)
                    best = (e.Reply, score);
            }
            return best.Item2 >= minScore && best.Item1.Length > 0
                ? (best.Item1, best.Item2)
                : null;
        }
    }

    // Canonicalizes tokens through the synonym table: both words of a
    // taught pair fold to the same key (lexicographically smaller), so a
    // query reworded with a synonym still matches its exemplar. Fast-path
    // when no pairs are taught.
    private HashSet<string> Fold(HashSet<string> tokens)
    {
        if (_synonyms.Count == 0) return tokens;
        var folded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in tokens)
        {
            var key = t;
            if (_synonyms.TryGetValue(t, out var alt) && string.CompareOrdinal(alt, t) < 0)
                key = alt;
            folded.Add(key);
        }
        return folded;
    }

    // Lowercase, strip punctuation, collapse whitespace — "Hey! How's it
    // going?" and "hey hows it going" are the same utterance.
    internal static string Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var chars = text.Trim().ToLowerInvariant()
            .Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '\'')
            .ToArray();
        var s = new string(chars);
        return Regex.Replace(s, @"\s+", " ").Replace("'", "").Trim();
    }

    private static HashSet<string> TokensOf(string norm) => norm.Length == 0
        ? []
        : [.. norm.Split(' ', StringSplitOptions.RemoveEmptyEntries)];

    private static double Jaccard(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0;
        int inter = 0;
        foreach (var t in a)
            if (b.Contains(t)) inter++;
        return (double)inter / (a.Count + b.Count - inter);
    }

    /// <summary>Serializes the book (user, reply, source triples).</summary>
    public List<string[]> Snapshot()
    {
        lock (_gate) return [.. _entries.Select(e => new[] { e.User, e.Reply, e.Source })];
    }

    /// <summary>Restores the book from a snapshot.</summary>
    public void Restore(IEnumerable<string[]> entries)
    {
        lock (_gate)
        {
            _entries.Clear();
            foreach (var e in entries)
            {
                if (e.Length < 2 || e[0].Length == 0) continue;
                var tokens = TokensOf(e[0]);
                if (tokens.Count == 0) continue;
                _entries.Add(new Entry
                {
                    User = e[0], Reply = e[1],
                    Source = e.Length > 2 ? e[2] : "dialogue", Tokens = tokens,
                });
            }
        }
    }
}
