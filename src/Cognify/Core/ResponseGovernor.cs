namespace Cognify.Core;

/// <summary>
/// FEATURE 28 — the length governor: answer length matches question
/// weight. A bare "hi" earns one sentence; a two-clause question with a
/// question word earns up to three. The governor only TRIMS — it never
/// pads a reply with filler, because a short truthful answer beats a long
/// padded one.
/// </summary>
public static class ResponseGovernor
{
    /// <summary>Estimates how many sentences the reply should carry (1..3).</summary>
    public static int TargetSentences(string stimulus, double rate = 1.0)
    {
        // The conversational dial expands the budget: a talkative mind
        // (rate > 1.5) speaks roughly double; above 1.25 a sentence more.
        int baseTarget = TargetSentencesBase(stimulus);
        if (rate > 1.5) return Math.Min(4, baseTarget + 2);
        if (rate > 1.25) return Math.Min(4, baseTarget + 1);
        return baseTarget;
    }

    private static int TargetSentencesBase(string stimulus)
    {
        if (string.IsNullOrWhiteSpace(stimulus)) return 1;
        var text = stimulus.Trim();
        int tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        bool asks = text.StartsWith("what", StringComparison.OrdinalIgnoreCase)
                 || text.StartsWith("why", StringComparison.OrdinalIgnoreCase)
                 || text.StartsWith("how", StringComparison.OrdinalIgnoreCase)
                 || text.StartsWith("explain", StringComparison.OrdinalIgnoreCase)
                 || text.StartsWith("describe", StringComparison.OrdinalIgnoreCase)
                 || text.Contains('?');
        int clauses = text.Count(c => c == ',' || c == ';' || c == ' ');
        // Weight: tiny greetings → 1; questions with substance → 2..3.
        if (tokens <= 3 && !asks) return 1;
        if (!asks) return tokens <= 8 ? 1 : 2;
        return clauses > 12 || tokens > 16 ? 3 : 2;
    }

    /// <summary>Trims a draft to the target sentence count (never grows it).
    /// Sentences are split on ., !, ? — a reply with no terminator counts
    /// as one sentence and passes untouched.</summary>
    public static string Trim(string content, int target)
    {
        if (string.IsNullOrWhiteSpace(content) || target < 1) return content;
        var sentences = new List<string>();
        int start = 0;
        for (int i = 0; i < content.Length; i++)
        {
            if (content[i] is '.' or '!' or '?')
            {
                // Swallow trailing quotes/brackets, skip decimal dots.
                if (i + 1 < content.Length && char.IsDigit(content[i + 1])) continue;
                sentences.Add(content[start..(i + 1)].Trim());
                start = i + 1;
            }
        }
        if (start < content.Length)
        {
            var tail = content[start..].Trim();
            if (tail.Length > 0) sentences.Add(tail);
        }
        if (sentences.Count <= target) return content;
        return string.Join(' ', sentences.Take(target));
    }
}
