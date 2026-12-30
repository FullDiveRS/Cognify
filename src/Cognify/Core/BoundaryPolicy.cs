namespace Cognify.Core;

/// <summary>
/// FEATURE 19 — knowledge boundaries: an honest mind says "I don't know"
/// instead of confabulating. These helpers detect lookup-style questions
/// and extract their topic word; the Mind applies them against its actual
/// knowledge and memory. Boundaries only fire when there is genuinely
/// nothing to answer with — taught facts and remembered context still win.
/// </summary>
public static class BoundaryPolicy
{
    private static readonly string[] QuestionStarts =
        { "what", "who", "when", "where" };

    /// <summary>True for "what/who/when/where is X" lookup questions.</summary>
    public static bool IsLookupQuestion(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var tokens = Emotions.MoodEngine.Tokenize(text);
        if (tokens.Count == 0) return false;
        var first = tokens[0];
        if (!QuestionStarts.Contains(first)) return false;
        // Genuine lookups are "what/who/when/where IS/WAS X" — not "what time
        // is it" (the clock tool), not math ("what is 2 + 2", the calculator).
        if (tokens.Count < 3 || tokens[1] is not ("is" or "are" or "was")) return false;
        if (tokens.Any(t => t.Any(char.IsDigit))) return false;
        // Not a meta-question the other builtins own.
        if (text.Contains("about me", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("did you say", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("day is it", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("the date", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("dream", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("mean", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("define", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("on your mind", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("thinking about", StringComparison.OrdinalIgnoreCase))
            return false;
        // Word-form arithmetic ("what is twenty plus five") is math, not a
        // world-knowledge lookup.
        if (text.Contains(" plus ", StringComparison.OrdinalIgnoreCase) ||
            text.Contains(" minus ", StringComparison.OrdinalIgnoreCase) ||
            text.Contains(" times ", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("divided by", StringComparison.OrdinalIgnoreCase))
            return false;
        // Questions about the MIND itself ("what are your goals?") are
        // self-knowledge, never world-knowledge lookups.
        if (text.Contains("your ", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    /// <summary>The lookup's topic: the longest content word in the question.</summary>
    public static string TopicOf(string text)
    {
        var tokens = Emotions.MoodEngine.Tokenize(text);
        string? best = null;
        foreach (var t in tokens)
        {
            if (t.Length < 3 || Emotions.MoodEngine.IsStopWord(t) ||
                QuestionStarts.Contains(t) ||
                t is "is" or "are" or "was" or "the" or "mean" or "means")
                continue;
            if (best is null || t.Length > best.Length) best = t;
        }
        return best ?? "";
    }
}
