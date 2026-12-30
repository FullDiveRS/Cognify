namespace Cognify.Learning;

/// <summary>
/// FEATURE 43 — the error diary: the mind remembers its own mistakes and
/// the correction, so a matching situation pulls the note up BEFORE it
/// answers the same way twice. Entries are matched by token overlap
/// (case-insensitive); corrections can be empty when the mind only knows
/// that a situation went badly — it then at least answers carefully.
/// Negative feedback auto-captures the last exchange.
/// </summary>
public sealed class ErrorDiary
{
    /// <summary>One remembered mistake.</summary>
    public sealed record Entry(string Situation, string Correction, string FlawedReply);

    private readonly object _gate = new();
    private readonly List<Entry> _entries = [];

    /// <summary>Recorded entries (newest last).</summary>
    public int Count { get { lock (_gate) return _entries.Count; } }

    /// <summary>Notes a mistake. Empty correction allowed.</summary>
    public bool Note(string situation, string correction, string flawedReply)
    {
        if (string.IsNullOrWhiteSpace(situation)) return false;
        lock (_gate)
        {
            _entries.Add(new Entry(situation.Trim(), (correction ?? "").Trim(),
                (flawedReply ?? "").Trim()));
            if (_entries.Count > 64) _entries.RemoveAt(0);   // diary stays recent
            return true;
        }
    }

    /// <summary>The entry whose situation best matches the text, or null.</summary>
    public Entry? Match(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var tokens = Emotions.MoodEngine.Tokenize(text)
            .Where(t => !Emotions.MoodEngine.IsStopWord(t))
            .ToHashSet();
        if (tokens.Count == 0) return null;
        lock (_gate)
        {
            Entry? best = null;
            double bestScore = 0;
            foreach (var e in _entries)
            {
                var sit = Emotions.MoodEngine.Tokenize(e.Situation)
                    .Where(t => !Emotions.MoodEngine.IsStopWord(t))
                    .ToHashSet();
                if (sit.Count == 0) continue;
                double overlap = (double)sit.Count(t => tokens.Contains(t)) / sit.Count;
                if (overlap > bestScore) { best = e; bestScore = overlap; }
            }
            return bestScore >= 0.5 ? best : null;
        }
    }
}
