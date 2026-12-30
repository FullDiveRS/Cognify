namespace Cognify.Core;

/// <summary>
/// FEATURE 70 — hypothesis bookkeeping: "assume X" opens a numbered
/// hypothesis with a status; the list can be inspected and resolved.
/// </summary>
public sealed class HypothesisBook
{
    private readonly List<Entry> _entries = new();

    public sealed record Entry(string Text, string Status = "open");

    public IReadOnlyList<Entry> Entries => _entries;

    /// <summary>Opens a hypothesis; returns its label ("H1").</summary>
    public string Assume(string text)
    {
        var clean = text.Trim().TrimEnd('.', '!', '?').Trim();
        if (clean.Length > 120) clean = clean.Substring(0, 120).Trim();
        _entries.Add(new Entry(clean));
        return $"H{_entries.Count}";
    }

    public bool SetStatus(int index, string status)
    {
        if (index < 1 || index > _entries.Count) return false;
        var e = _entries[index - 1];
        _entries[index - 1] = e with { Status = status };
        return true;
    }

    /// <summary>Renders the list, oldest first ("H1: ... (open)").</summary>
    public string Render()
    {
        if (_entries.Count == 0) return "";
        return string.Join("\n", _entries.Select((e, i) => $"H{i + 1}: {e.Text} ({e.Status})"));
    }

    /// <summary>True when the input opens a hypothesis.</summary>
    public static bool IsAssumption(string text)
    {
        var flat = text.ToLowerInvariant().Trim();
        return flat.StartsWith("assume ") || flat.StartsWith("suppose ") ||
               flat.StartsWith("hypothetically ") || flat.StartsWith("let's say ");
    }

    /// <summary>Parses "confirm/reject hypothesis 2" style commands.</summary>
    public static (int Index, string Status)? ParseResolution(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text.ToLowerInvariant(),
            @"(confirm|reject|drop)\s+(?:hypothesis\s+)?h?(\d+)");
        if (!m.Success) return null;
        var status = m.Groups[1].Value == "confirm" ? "confirmed" : "rejected";
        return (int.Parse(m.Groups[2].Value), status);
    }

    private static readonly System.Text.RegularExpressions.Regex Regex =
        new(@"(confirm|reject|drop)\s+(?:hypothesis\s+)?h?(\d+)",
            System.Text.RegularExpressions.RegexOptions.Compiled);
}
