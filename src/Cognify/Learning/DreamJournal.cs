namespace Cognify.Learning;

/// <summary>
/// FEATURE 51 — the dream journal: every dreaming session is written down,
/// so the mind can later answer "what did you dream about?" instead of
/// forgetting its own night-life. Entries are cycle-stamped; the journal
/// keeps the last 32 sessions.
/// </summary>
public sealed class DreamJournal
{
    private readonly object _gate = new();
    private readonly List<(int Cycle, IReadOnlyList<string> Lines)> _sessions = [];

    /// <summary>Recorded dreaming sessions so far.</summary>
    public int Count { get { lock (_gate) return _sessions.Count; } }

    /// <summary>Writes one dreaming session into the journal.</summary>
    public void Record(int cycle, IReadOnlyList<string> lines)
    {
        if (lines is null || lines.Count == 0) return;
        lock (_gate)
        {
            _sessions.Add((cycle, lines));
            if (_sessions.Count > 32) _sessions.RemoveAt(0);
        }
    }

    /// <summary>The most recent session, or null when the mind never dreamed.</summary>
    public IReadOnlyList<string>? Latest()
    {
        lock (_gate) return _sessions.Count > 0 ? _sessions[^1].Lines : null;
    }

    /// <summary>The last <paramref name="max"/> sessions, oldest first.</summary>
    public IReadOnlyList<string> Recent(int max = 3)
    {
        lock (_gate)
        {
            return _sessions.TakeLast(Math.Max(0, max))
                .Select(s => $"cycle {s.Cycle}: " + string.Join(" | ", s.Lines))
                .ToList();
        }
    }
}
