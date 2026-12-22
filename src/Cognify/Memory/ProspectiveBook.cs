namespace Cognify.Memory;

/// <summary>
/// FEATURE 11 — prospective memory: remembering to DO something LATER.
/// The mind stores a trigger (words to watch for in future input) and an
/// action ("remind me about rent"). Every cycle, incoming text is checked
/// against the pending triggers; a match fires the action once (one-shot
/// by default) and lands in episodic memory. This is the remember-the-future
/// half of the memory system — everything else in the store looks backward.
/// </summary>
public sealed class ProspectiveBook
{
    /// <summary>One stored intention.</summary>
    public sealed record Reminder(string Trigger, string Action, bool OneShot = true);

    private readonly object _gate = new();
    private readonly List<(Reminder Item, bool Fired)> _items = [];

    /// <summary>How many intentions are stored (fired one-shots included).</summary>
    public int Count { get { lock (_gate) return _items.Count; } }

    /// <summary>Pending (not yet fired) intentions.</summary>
    public int Pending { get { lock (_gate) return _items.Count(i => !i.Fired); } }

    /// <summary>Stores an intention. Trigger should be 1-4 content words.</summary>
    public bool Add(string trigger, string action, bool oneShot = true)
    {
        if (string.IsNullOrWhiteSpace(trigger) || string.IsNullOrWhiteSpace(action))
            return false;
        lock (_gate)
        {
            _items.Add((new Reminder(trigger.Trim(), action.Trim(), oneShot), false));
            return true;
        }
    }

    /// <summary>
    /// Checks incoming text against pending triggers. A trigger fires when
    /// ALL of its words appear in the text (order ignored), or the whole
    /// trigger string is contained verbatim. Returns the fired actions and
    /// marks one-shots done; recurring triggers stay pending.
    /// </summary>
    public List<string> Check(string text)
    {
        var fired = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return fired;
        var tokens = Tokenize(text);
        lock (_gate)
        {
            foreach (var (item, wasFired) in _items.ToArray())
            {
                if (wasFired && item.OneShot) continue;
                if (!Matches(item.Trigger, tokens, text)) continue;
                fired.Add(item.Action);
                int i = _items.FindIndex(x => x.Item == item);
                _items[i] = (item, true);
            }
        }
        return fired;
    }

    private static bool Matches(string trigger, HashSet<string> tokens, string text)
    {
        if (text.Contains(trigger, StringComparison.OrdinalIgnoreCase)) return true;
        var words = Tokenize(trigger);
        return words.Count > 0 && words.All(tokens.Contains);
    }

    private static HashSet<string> Tokenize(string text) =>
        new(text.ToLowerInvariant()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim(',', '.', '!', '?', '"', '\'', ';', ':'))
                .Where(t => t.Length > 1));
}
