namespace Cognify.Core;

/// <summary>
/// FEATURE 13 — consolidation replay: like sleep, the mind re-summarizes
/// old episodic traces into compact semantic facts. Each episode is
/// consolidated ONCE (tracked by id), distilled to its first clause under
/// a length cap, and re-stored as a LongTerm memory with source
/// "consolidation" — so recall later finds the gist, not just the raw
/// transcript. Mirrors what replay does for transformers: a second,
/// cleaner pass over the same experience.
/// </summary>
public sealed class Consolidator
{
    private readonly object _gate = new();
    private readonly HashSet<Guid> _done = [];

    /// <summary>How many episodes have been consolidated so far.</summary>
    public int Done { get { lock (_gate) return _done.Count; } }

    /// <summary>Distills up to <paramref name="maxCount"/> unconsolidated
    /// episodes; returns the summary lines (caller stores them).</summary>
    public List<string> Run(IReadOnlyList<Memory.MemoryRecord> episodes,
                            Func<string, string> topicOf, int maxCount)
    {
        var summaries = new List<string>();
        lock (_gate)
        {
            foreach (var ep in episodes
                         .Where(m => !_done.Contains(m.Id))
                         .OrderBy(m => m.CreatedAt)
                         .Take(Math.Max(0, maxCount)))
            {
                var topic = topicOf(ep.Content);
                var clause = ep.Content.TrimEnd('.', '!', '?');
                var first = clause.Split('.', '!', '?')[0].Trim();
                if (first.Length > 90) first = first[..90] + "...";
                summaries.Add($"earlier I learned about {topic} — {first}");
                _done.Add(ep.Id);
            }
        }
        return summaries;
    }
}
