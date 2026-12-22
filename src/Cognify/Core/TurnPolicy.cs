namespace Cognify.Core;

/// <summary>
/// FEATURE 48 — the turn-taking policy: knowing when NOT to perform.
/// Trivial back-channel inputs ("ok", "hmm", "lol", "yeah", "nope") get a
/// minimal acknowledgment instead of a full composition — the mind does
/// not deliver a paragraph for a grunt. A line is trivial when it is short,
/// asks no question, and carries no content word.
/// </summary>
public static class TurnPolicy
{
    private static readonly HashSet<string> BackChannels = new(StringComparer.Ordinal)
        { "ok", "okay", "hmm", "hmmm", "hm", "lol", "lmao", "haha", "hehe",
          "yes", "yeah", "yep", "yup", "no", "nope", "nah", "sure", "fine",
          "wow", "oh", "uh", "um", "hey", "hi", "hello", "bye", "thanks",
          "thank", "great", "nice", "cool" };

    /// <summary>True when the input deserves only a brief acknowledgment.</summary>
    public static bool IsTrivial(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        var tokens = Emotions.MoodEngine.Tokenize(text);
        if (tokens.Contains("?")) return false;                 // questions matter
        if (tokens.Count > 3) return false;
        if (text.Contains('?')) return false;
        return tokens.All(t => BackChannels.Contains(t) ||
                              Emotions.MoodEngine.IsStopWord(t));
    }

    /// <summary>The minimal acknowledgment reply.</summary>
    public const string Acknowledgment = "noted.";
}
