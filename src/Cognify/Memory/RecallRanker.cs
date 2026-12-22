using Cognify.Emotions;

namespace Cognify.Memory;

/// <summary>
/// Round-18 memory band: ranked recall (FEATURE 51), a topic index for
/// fast keyword recall (FEATURE 52), episodic tag extraction (FEATURE 56)
/// and the Ebbinghaus spacing factor (FEATURE 55).
/// </summary>
public static class RecallRanker
{
    /// <summary>
    /// FEATURE 51 — blends three signals into one recall order: the
    /// incoming position (which already carries relevance from the recall
    /// engine and mood-congruence from OrderRecall), recency, and stored
    /// importance. Position is kept as a prior, not discarded.
    /// </summary>
    public static IReadOnlyList<MemoryRecord> Rank(
        IReadOnlyList<MemoryRecord> recall, DateTimeOffset now)
    {
        if (recall.Count <= 1) return recall;
        var n = recall.Count;
        var ranked = recall
            .Select((rec, i) => (Rec: rec, Score:
                0.40 * (n - i) / n +                       // position prior
                0.30 * Recency(rec, now) +                 // recency
                0.30 * rec.Importance))                    // stored importance
            .OrderByDescending(p => p.Score)
            .ThenBy(p => Array.IndexOf(recall.ToArray(), p.Rec))
            .Select(p => p.Rec)
            .ToList();
        return ranked;
    }

    private static double Recency(MemoryRecord rec, DateTimeOffset now)
    {
        var age = now - (rec.LastRecalledAt ?? rec.CreatedAt);
        var minutes = Math.Max(0, age.TotalMinutes);
        return 1.0 / (1.0 + minutes / 30.0);   // Ebbinghaus-style half-life
    }

    /// <summary>
    /// FEATURE 55 — the spacing factor: a trace that has been recalled
    /// several times decays more slowly (retrieval practice strengthens
    /// memory, exactly the Ebbinghaus spacing effect).
    /// </summary>
    public static double SpacedDecay(double baseRate, int recallCount) =>
        baseRate * Math.Max(0.35, 1.0 - 0.1 * recallCount);

    /// <summary>FEATURE 56 — capitalized non-initial words are treated as
    /// episodic tags (names, places); plus the weekday the episode happened.</summary>
    public static string[] ExtractTags(string content, DateTimeOffset when)
    {
        var tags = new List<string>();
        var words = content.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 1; i < words.Length; i++)
        {
            var w = words[i].Trim(',', '.', '!', '?', ';', ':', '"');
            if (w.Length > 1 && char.IsUpper(w[0]) &&
                !IsCommonUpper(w))
                tags.Add(w);
        }
        tags.Add(when.ToString("ddd"));
        return tags.Distinct().Take(4).ToArray();
    }

    private static bool IsCommonUpper(string w) =>
        w is "I" or "I'm" or "I've" or "Monday" or "Tuesday" or "Wednesday"
            or "Thursday" or "Friday" or "Saturday" or "Sunday";
}

/// <summary>
/// FEATURE 52 — a keyword index over stored memories: topics are the
/// content words (>3 chars, not stopwords); lookup is O(1) per topic.
/// </summary>
public sealed class TopicIndex
{
    private readonly object _gate = new();
    private readonly Dictionary<string, List<MemoryRecord>> _byTopic = new();

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "that", "this", "with", "from", "have", "just", "really", "about",
        "would", "could", "should", "there", "their", "they", "them",
        "then", "than", "what", "when", "where", "which", "while", "very",
    };

    public void Update(MemoryRecord record)
    {
        lock (_gate)
        {
            foreach (var topic in TopicsOf(record.Content))
            {
                if (!_byTopic.TryGetValue(topic, out var list))
                    _byTopic[topic] = list = new List<MemoryRecord>();
                if (!list.Contains(record)) list.Add(record);
            }
        }
    }

    public IReadOnlyList<MemoryRecord> Lookup(string topic)
    {
        lock (_gate)
        {
            return _byTopic.TryGetValue(topic.Trim().ToLowerInvariant(),
                out var list) ? list.ToList() : new List<MemoryRecord>();
        }
    }

    /// <summary>The most frequently indexed topics, most-used first.</summary>
    public IReadOnlyList<string> TopTerms(int max = 5)
    {
        lock (_gate)
        {
            return _byTopic
                .OrderByDescending(kv => kv.Value.Count)
                .ThenBy(kv => kv.Key, StringComparer.Ordinal)
                .Take(max).Select(kv => kv.Key).ToList();
        }
    }

    public static IEnumerable<string> TopicsOf(string content)
    {
        foreach (var raw in content.ToLowerInvariant().Split(
                     new[] { ' ', ',', '.', '!', '?', ';', ':' },
                     StringSplitOptions.RemoveEmptyEntries))
        {
            var w = raw.Trim();
            if (w.Length > 3 && !StopWords.Contains(w))
                yield return w;
        }
    }
}
