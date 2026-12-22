namespace Cognify.Emotions;

using Cognify.Core;

/// <summary>
/// FEATURE 1 — the slow mood: a baseline feeling that drifts over many
/// cycles instead of being re-decided every stimulus. Events nudge it
/// (weighted by intensity), it decays toward neutral on its own, and it
/// colors recall: FEATURE 2 lives in <see cref="OrderRecall"/>, which
/// surfaces memories whose emotional tone is CLOSEST to the current mood
/// (a low mood pulls bittersweet traces up, a bright one surfaces the
/// good ones). Pure arithmetic, deterministic.
/// </summary>
public sealed class SlowMood
{
    private readonly object _gate = new();

    /// <summary>Baseline valence, -1 (gloomy) .. +1 (bright). Starts neutral.</summary>
    public double Valence { get; private set; }

    /// <summary>Baseline arousal, 0 (calm) .. 1 (wired).</summary>
    public double Arousal { get; private set; } = 0.3;

    /// <summary>How strongly one cycle's feeling can move the baseline.</summary>
    public double Plasticity { get; set; } = 0.18;

    /// <summary>Per-cycle decay toward neutral.</summary>
    public double Decay { get; set; } = 0.03;

    /// <summary>Nudges the baseline from this cycle's felt emotion.
    /// Call once per cognitive cycle.</summary>
    public void Update(EmotionalState? state, StimulusKind kind)
    {
        lock (_gate)
        {
            Valence *= 1 - Decay;                       // drift toward neutral
            Arousal += (0.3 - Arousal) * Decay;
            if (state is null) return;

            // Map the dominant emotion onto the valence axis (fear/anger
            // are negative-valence, joy is positive; surprise adds arousal).
            double v = state.Dominant switch
            {
                EmotionType.Joy => 0.8,
                EmotionType.Love or EmotionType.Trust => 0.6,
                EmotionType.Anticipation => 0.3,
                EmotionType.Surprise => 0.0,
                EmotionType.Fear => -0.8,
                EmotionType.Anger => -0.7,
                EmotionType.Sadness => -0.9,
                EmotionType.Disgust => -0.6,
                _ => 0.0,
            };
            double k = Plasticity * Math.Clamp(0.4 + 0.6 * state.DominantIntensity, 0, 1);
            Valence = Math.Clamp(Valence + (v - Valence) * k, -1, 1);
            Arousal = Math.Clamp(Arousal + (Math.Clamp(state.DominantIntensity, 0, 1) - Arousal) * k, 0, 1);
        }
    }

    /// <summary>One-word read of the current mood for traces and replies.</summary>
    public string Word()
    {
        lock (_gate)
        {
            return (Valence, Arousal) switch
            {
                ( > 0.35, > 0.55) => "bright",
                ( > 0.35, _) => "content",
                ( < -0.35, > 0.55) => "tense",
                ( < -0.35, _) => "low",
                (_, > 0.6) => "restless",
                _ => "steady",
            };
        }
    }

    /// <summary>FEATURE 2 — mood-congruent recall ordering: memories whose
    /// tone is closest to the current mood surface first. A neutral mood
    /// prefers neutral memories, so the ordering is informative either way.</summary>
    public IReadOnlyList<Memory.MemoryRecord> OrderRecall(IReadOnlyList<Memory.MemoryRecord> recalled)
    {
        if (recalled.Count <= 1) return recalled;
        double v;
        lock (_gate) v = Valence;
        return recalled
            .Select(m =>
            {
                double tone = Tone(m.Content);
                double distance = Math.Abs(tone - v);
                // Congruence bonus: a memory on the SAME side of neutral as
                // the current mood is pulled forward even when the mood is
                // still mild (otherwise mild moods preferred neutral traces).
                if (v != 0 && tone != 0 && Math.Sign(tone) == Math.Sign(v))
                    distance -= 0.4;
                return (Record: m, Key: distance);
            })
            .OrderBy(p => p.Key)
            .ThenBy(p => p.Record.CreatedAt)
            .Select(p => p.Record)
            .ToList();
    }

    // Tiny tone estimator: (+words - -words) / max(1, total), in -1..1.
    private static readonly string[] PositiveWords =
        { "good", "great", "happy", "love", "win", "bright", "joy", "best", "nice", "calm", "fun", "sunny", "winning", "loved", "wonderful", "glad", "peaceful" };
    private static readonly string[] NegativeWords =
        { "bad", "sad", "hate", "lose", "dark", "fear", "worst", "angry", "pain", "fail", "cold", "lonely", "failed", "loss", "tense", "restless", "awful" };

    /// <summary>Tone of a text in -1..1 (public for tests and reuse).</summary>
    public static double Tone(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        int pos = 0, neg = 0;
        foreach (var t in text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var word = t.Trim(',', '.', '!', '?', '"', '\'');
            if (Array.IndexOf(PositiveWords, word) >= 0) pos++;
            else if (Array.IndexOf(NegativeWords, word) >= 0) neg++;
        }
        int total = pos + neg;
        return total == 0 ? 0 : Math.Clamp((pos - neg) / (double)total, -1, 1);
    }
}
