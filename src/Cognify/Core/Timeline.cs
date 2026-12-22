namespace Cognify.Core;

/// <summary>
/// FEATURE 12 — the autobiographical timeline: a running diary of the
/// mind's significant moments, each stamped with the cycle it happened in.
/// Milestones (first dialogue learned, first consolidation, first dream)
/// are recorded explicitly; vivid moments (flashbulb-grade emotion) are
/// recorded automatically each cycle. Newest last, capped at 64 entries —
/// a life story, not a transcript.
/// </summary>
public sealed class Timeline
{
    private readonly object _gate = new();
    private readonly List<(int Cycle, string Moment)> _entries = [];

    /// <summary>Recorded moments so far.</summary>
    public int Count { get { lock (_gate) return _entries.Count; } }

    /// <summary>Records a moment; duplicates at the same cycle are skipped.</summary>
    public void Record(int cycle, string moment)
    {
        if (string.IsNullOrWhiteSpace(moment)) return;
        lock (_gate)
        {
            if (_entries.Count > 0 && _entries[^1].Cycle == cycle &&
                _entries[^1].Moment == moment) return;
            _entries.Add((cycle, moment.Trim()));
            if (_entries.Count > 64) _entries.RemoveAt(0);
        }
    }

    /// <summary>The last <paramref name="max"/> moments, oldest first.</summary>
    public IReadOnlyList<string> Recent(int max = 8)
    {
        lock (_gate)
        {
            return _entries.TakeLast(Math.Max(0, max))
                .Select(e => $"cycle {e.Cycle}: {e.Moment}")
                .ToList();
        }
    }
}
