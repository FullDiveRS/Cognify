namespace Cognify.Core;

/// <summary>
/// FEATURE 23 — coreference tracking: resolve "it/he/she/they" against the
/// last few turns so follow-up questions land on the right subject. The
/// tracker remembers the last content word of what the user said (the
/// antecedent); when the next line is a pronoun-only question ("where was
/// it?"), the pronoun is swapped for the antecedent BEFORE memory retrieval
/// and dialogue matching — the raw text still lands in memory untouched.
/// </summary>
public sealed class CoreferenceTracker
{
    private string? _antecedent;

    private static readonly string[] Pronouns =
        { "it", "he", "she", "they", "him", "her", "them" };

    private static readonly HashSet<string> QuestionOpeners = new(StringComparer.Ordinal)
        { "where", "when", "who", "what", "why", "how", "does", "do", "did",
          "is", "are", "was", "were", "can", "could", "will", "would" };

    /// <summary>Records the antecedent from a finished turn: the LAST
    /// content word (≥ 4 chars, not a stop word, not a pronoun).</summary>
    public void Update(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        string? last = null;
        foreach (var raw in Emotions.MoodEngine.Tokenize(text))
        {
            if (raw.Length < 4 || Emotions.MoodEngine.IsStopWord(raw)) continue;
            if (Array.IndexOf(Pronouns, raw) >= 0) continue;
            last = raw;
        }
        if (last is not null) _antecedent = last;
    }

    /// <summary>
    /// Resolves pronoun-only follow-ups. A line qualifies when it contains
    /// a pronoun and NO other content word (question words, auxiliaries and
    /// stop words don't count). Returns the resolved text, or the input.
    /// </summary>
    public string Resolve(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || _antecedent is null) return text;
        var tokens = Emotions.MoodEngine.Tokenize(text);
        bool hasPronoun = tokens.Any(t => Array.IndexOf(Pronouns, t) >= 0);
        if (!hasPronoun) return text;
        // Substitute when the pronoun is the only content word, OR the line
        // is a question — "where does it live?" must resolve even though it
        // carries the predicate verb "live".
        bool pronounOnly = !tokens.Any(t =>
            t.Length >= 4 &&
            !Emotions.MoodEngine.IsStopWord(t) &&
            Array.IndexOf(Pronouns, t) < 0);
        bool isQuestion = text.Contains('?') ||
            tokens.Take(2).Any(QuestionOpeners.Contains);
        if (!pronounOnly && !isQuestion) return text;

        // Swap the first pronoun (punctuation-stripped) for the antecedent.
        var parts = text.Split(' ');
        for (int i = 0; i < parts.Length; i++)
        {
            var bare = parts[i].Trim(',', '.', '!', '?', '"', '\'', ';', ':');
            if (Array.IndexOf(Pronouns, bare.ToLowerInvariant()) >= 0)
            {
                parts[i] = parts[i].Replace(bare, _antecedent);
                return string.Join(' ', parts);
            }
        }
        return text;
    }
}
