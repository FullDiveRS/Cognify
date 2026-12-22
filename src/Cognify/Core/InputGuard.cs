namespace Cognify.Core;

/// <summary>
/// Round-15 input guards — three cheap honest checks that run before any
/// content band: silence (empty input is real input), duplicates (the user
/// re-sent the same text), and breadth (a very long input deserves an
/// acknowledgment of its size, not a one-line stumble).
/// </summary>
public static class InputGuard
{
    /// <summary>FEATURE 98 — empty or whitespace-only input.</summary>
    public static bool IsSilence(string text) => string.IsNullOrWhiteSpace(text);

    /// <summary>
    /// FEATURE 97 — the exact same non-empty text as last turn. Repeatable
    /// self-directed commands (dream visits) are exempt: the caller decides
    /// what may legitimately be done twice.
    /// </summary>
    public static bool IsDuplicate(string current, string last)
    {
        if (string.IsNullOrWhiteSpace(current) || string.IsNullOrWhiteSpace(last)) return false;
        return string.Equals(current.Trim(), last.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>FEATURE 99 — a very long input deserves breadth.</summary>
    public static bool IsVeryLong(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 60;

    public static string SilenceLine() => "I'm here — did you want to say something?";
    public static string DuplicateLine() => "You sent that twice — I heard it the first time.";
    public static string BreadthLine() => "That's a lot to take in — I've got all of it; tell me where to start.";
}
