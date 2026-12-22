namespace Cognify.Goals;

/// <summary>
/// FEATURE 6 — the curiosity engine: the mind notices the words it USES
/// but cannot EXPLAIN. Every trained line feeds <see cref="Observe"/>;
/// unknown words accumulate a count (the information gap). A periodic scan
/// turns the biggest gaps into real goals on the goal module ("learn about
/// X"), and teaching the word satisfies the goal. The mind literally grows
/// to-do items about its own ignorance — curiosity as bookkeeping, no
/// mystical machinery.
/// </summary>
public sealed class CuriosityEngine
{
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _gaps = new(StringComparer.Ordinal);

    /// <summary>Creates the engine. <paramref name="knownWords"/> provides the
    /// vocabulary the mind can already explain (meanings + dialogue keys).</summary>
    public CuriosityEngine(Func<IEnumerable<string>> knownWords) => _knownWords = knownWords;

    private readonly Func<IEnumerable<string>> _knownWords;
    private HashSet<string> _known = new(StringComparer.Ordinal);

    /// <summary>Records one observed token. Long alpha tokens only.</summary>
    public void Observe(string token)
    {
        if (token.Length < 4 || !token.All(char.IsLetter)) return;
        lock (_gate)
        {
            if (_known.Contains(token.ToLowerInvariant())) return;
            var key = token.ToLowerInvariant();
            _gaps[key] = Math.Min(_gaps.TryGetValue(key, out var c) ? c + 1 : 1, 60);
        }
    }

    /// <summary>Refreshes the known-vocabulary view (call after training).</summary>
    public void RefreshKnown()
    {
        lock (_gate)
        {
            _known = new HashSet<string>(
                _knownWords().Select(w => w.ToLowerInvariant()), StringComparer.Ordinal);
            foreach (var word in _known) _gaps.Remove(word);
        }
    }

    /// <summary>Top unresolved gaps, biggest first.</summary>
    public List<(string Word, int Count)> TopGaps(int max = 5)
    {
        lock (_gate)
            return _gaps.OrderByDescending(kv => kv.Value)
                .ThenBy(kv => kv.Key, StringComparer.Ordinal)
                .Take(max)
                .Select(kv => (kv.Key, kv.Value))
                .ToList();
    }

    /// <summary>
    /// Turns the top gaps into goals (one goal per word, capped). Returns
    /// the goals created. Call periodically — the engine itself is cheap.
    /// </summary>
    public List<Goal> EnsureGoals(GoalModule? goals, int maxNew = 2)
    {
        var created = new List<Goal>();
        if (goals is null) return created;
        foreach (var (word, count) in TopGaps(maxNew + 2))
        {
            if (count < 2) continue;                    // one sighting is noise
            string name = $"learn about {word}";
            if (goals.AllGoals().Any(g => g.Name == name)) continue;
            created.Add(goals.AddGoal(name,
                description: $"the mind uses '{word}' ({count}×) without knowing what it means",
                priority: Math.Clamp(0.3 + count / 60.0, 0.3, 0.8)));
        }
        return created;
    }

    /// <summary>Marks the word as learned: drops the gap (call after
    /// a meaning for the word exists).</summary>
    public void MarkLearned(string word)
    {
        lock (_gate)
        {
            _known.Add(word.ToLowerInvariant());
            _gaps.Remove(word.ToLowerInvariant());
        }
    }
}
