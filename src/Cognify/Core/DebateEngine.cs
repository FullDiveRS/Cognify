namespace Cognify.Core;

/// <summary>
/// FEATURE 35 — the debate module: for "should I …?" questions, two
/// internal personas argue from stored evidence. The FOR persona counts
/// positively-toned memories about the subject; the AGAINST persona counts
/// negatively-toned ones; the judge picks the side with more points, and
/// ties stay honest ("it depends"). Both cases are shown — the mind argues
/// with itself in the open instead of hiding one side. Tone comes from the
/// SlowMood's word-level estimator; evidence comes from recall about the
/// debate topic. Fully deterministic.
/// </summary>
public static class DebateEngine
{
    /// <summary>The verdict of one internal debate.</summary>
    public sealed record Verdict(string Topic, string Side, int Pro, int Con,
        IReadOnlyList<string> ProPoints, IReadOnlyList<string> ConPoints)
    {
        public string Render() =>
            "I weighed both sides of " + Topic + ": the case FOR (" + Pro + "): " +
            (ProPoints.Count > 0 ? string.Join("; ", ProPoints) : "nothing stored supports it") +
            "; the case AGAINST (" + Con + "): " +
            (ConPoints.Count > 0 ? string.Join("; ", ConPoints) : "nothing stored opposes it") +
            ". So I lean " + Side + ".";
    }

    private static readonly string[] QuestionWords =
        { "should", "i", "you", "we", "do", "does", "is", "are", "the", "a", "an",
          "or", "not", "to", "for", "against", "yes", "no", "me", "my", "it",
          "this", "that", "what", "how", "why", "can", "could", "would" };

    /// <summary>Extracts the debate subject: content words of the question.</summary>
    public static string TopicOf(string question)
    {
        var words = Emotions.MoodEngine.Tokenize(question)
            .Where(w => w.Length >= 3 && Array.IndexOf(QuestionWords, w) < 0)
            .ToList();
        return words.Count > 0 ? string.Join(' ', words) : question.Trim().ToLowerInvariant();
    }

    /// <summary>Runs the debate over recalled evidence about the topic.</summary>
    public static Verdict Weigh(string question, IReadOnlyList<Memory.MemoryRecord> evidence)
    {
        var topicWords = new HashSet<string>(
            TopicOf(question).Split(' ', StringSplitOptions.RemoveEmptyEntries),
            StringComparer.Ordinal);

        var pro = new List<string>();
        var con = new List<string>();
        foreach (var rec in evidence)
        {
            var tokens = Emotions.MoodEngine.Tokenize(rec.Content);
            if (!tokens.Any(topicWords.Contains)) continue;   // off-topic: not evidence
            double tone = Emotions.SlowMood.Tone(rec.Content);
            var gist = Mind.Truncate(rec.Content, 70);
            if (tone > 0.15) pro.Add(gist);
            else if (tone < -0.15) con.Add(gist);
        }

        string side = pro.Count > con.Count ? "for"
            : con.Count > pro.Count ? "against"
            : "it depends";
        return new Verdict(TopicOf(question), side, pro.Count, con.Count, pro, con);
    }
}
