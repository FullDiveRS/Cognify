using System.Text.RegularExpressions;

namespace Cognify.Core;

/// <summary>
/// Round 20 — the last FEATURES2 backlog: spelling confidence (61),
/// sentence-shape variety (62), third-party facts (64) and the
/// verbatim-echo audit (67).
/// </summary>
public static class Round20Helpers
{
    // FEATURE 62 — deterministic rotation so consecutive teaching turns
    // never reuse the same sentence template.
    private static readonly string[] Acknowledgments =
    {
        "noted.", "acknowledged.", "got it.", "understood.", "makes sense.",
    };

    public static string AcknowledgmentFor(int counter) =>
        Acknowledgments[Math.Abs(counter) % Acknowledgments.Length];

    private static readonly string[] Promises =
    {
        " I also picked up {0} new fact(s) from this.",
        " That's {0} new fact(s) stored for later.",
        " I've added {0} new fact(s) to what I know.",
        " {0} new fact(s) from this are on the shelf now.",
    };

    /// <summary>Rotated learning promise; every variant keeps the "new fact"
    /// marker the double-promise guard relies on.</summary>
    public static string PromiseFor(int counter, int facts) =>
        string.Format(Promises[Math.Abs(counter) % Promises.Length], facts);

    // FEATURE 61 — name the correction instead of silently fixing it.
    public static string? FoldNote(string original, string folded)
    {
        if (string.Equals(original, folded, StringComparison.Ordinal)) return null;
        var a = original.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var b = folded.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            if (a[i] != b[i])
                return $" (I read \"{a[i]}\" as \"{b[i]}\")";
        }
        return null;
    }

    // FEATURE 64 — "remember that bob is a chef" → teachable sentence.
    private static readonly Regex RememberThat = new(
        @"^remember that\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string? ParseRememberThat(string text)
    {
        var m = RememberThat.Match(text.Trim());
        if (!m.Success) return null;
        var clean = m.Groups[1].Value.Trim().TrimEnd('.', '!', '?');
        return clean.Length > 2 ? clean : null;
    }

    // FEATURE 67 — an unframed echo of the speaker's own words gets
    // honest framing instead of passing as an answer.
    public sealed record EchoVerdict(bool Flagged, string Framed);

    private static readonly string[] FramedMarkers =
        { "you said", "i heard", "i registered", "quoting", "echoing", "i read" };

    public static EchoVerdict? Check(string input, string reply)
    {
        var words = reply.ToLowerInvariant().Split(
            new[] { ' ', ',', '.', '!', '?', ';', ':', '"', '\'', '-', '—' },
            StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 6) return null;
        var flat = reply.ToLowerInvariant();
        if (FramedMarkers.Any(f => flat.Contains(f))) return null;
        var inputWords = input.ToLowerInvariant().Split(
            new[] { ' ', ',', '.', '!', '?', ';', ':', '"', '\'', '-', '—' },
            StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var echoWords = words.Count(inputWords.Contains);
        if (echoWords < words.Length * 0.8) return null;
        return new EchoVerdict(true, "I heard you: " + reply);
    }
}
