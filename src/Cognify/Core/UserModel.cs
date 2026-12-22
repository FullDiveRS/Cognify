namespace Cognify.Core;

/// <summary>
/// FEATURE 46 — user modeling: the mind builds a quiet picture of its
/// speaker from ordinary conversation — how many turns, how long the
/// messages run, which topics keep coming back, and whether the mood of
/// the exchange trends warm or cold. No profiles are invented, nothing is
/// stored beyond these observed aggregates; the model answers "what do you
/// know about me" with exactly what it actually saw.
/// </summary>
public sealed class UserModel
{
    private readonly object _gate = new();
    private int _turns;
    private long _totalWords;
    private double _toneSum;
    private readonly Dictionary<string, int> _topics = new(StringComparer.Ordinal);

    /// <summary>Updates the model with one observed turn.</summary>
    public void Observe(string text, double tone)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var tokens = Emotions.MoodEngine.Tokenize(text);
        lock (_gate)
        {
            _turns++;
            _totalWords += tokens.Count;
            _toneSum += tone;
            foreach (var t in tokens)
            {
                if (t.Length < 4 || Emotions.MoodEngine.IsStopWord(t)) continue;
                _topics[t] = _topics.TryGetValue(t, out var n) ? n + 1 : 1;
            }
        }
    }

    /// <summary>The observed picture of the speaker.</summary>
    public IReadOnlyDictionary<string, string> Profile()
    {
        lock (_gate)
        {
            var result = new Dictionary<string, string>
            {
                ["turns"] = _turns.ToString(),
                ["avg_words"] = _turns > 0
                    ? Math.Round((double)_totalWords / _turns, 1).ToString("G")
                    : "0",
                ["mood_trend"] = _turns == 0 ? "unknown"
                    : _toneSum / _turns > 0.15 ? "positive"
                    : _toneSum / _turns < -0.15 ? "negative"
                    : "neutral",
            };
            var topics = _topics.OrderByDescending(kv => kv.Value)
                .Where(kv => kv.Value >= 2)
                .Take(3).Select(kv => kv.Key).ToList();
            result["favorite_topics"] = topics.Count > 0
                ? string.Join(", ", topics) : "not enough data";
            return result;
        }
    }

    /// <summary>One-sentence rendering of the profile.</summary>
    public string Summarize()
    {
        var p = Profile();
        return $"so far I've heard {p["turns"]} turns from you; your messages " +
               $"average {p["avg_words"]} words; you keep coming back to " +
               $"{p["favorite_topics"]}; and the mood of our exchange reads {p["mood_trend"]}.";
    }
}
