namespace Cognify.Learning;

/// <summary>
/// FEATURE 37 — confidence calibration. Every feedback stimulus carries a
/// reward; the mind compares it with the confidence it CLAIMED for the
/// previous reply. Over time this yields a Brier score (mean squared error
/// of confidence vs outcome) and a plain-language verdict: is the mind's
/// own certainty trustworthy, over-confident, or timid? A calibrated mind
/// can then be trusted to know when it is guessing.
/// </summary>
public sealed class CalibrationTracker
{
    private readonly object _gate = new();
    private readonly List<(double Confidence, bool Correct)> _samples = [];

    /// <summary>Recorded (confidence, correct) pairs.</summary>
    public int Count { get { lock (_gate) return _samples.Count; } }

    /// <summary>Records one outcome. <paramref name="confidence"/> is what
    /// the mind claimed (0..1); <paramref name="correct"/> what actually
    /// happened (reward &gt; 0).</summary>
    public void Record(double confidence, bool correct)
    {
        lock (_gate)
        {
            _samples.Add((Math.Clamp(confidence, 0, 1), correct));
            if (_samples.Count > 512) _samples.RemoveAt(0);   // keep recent behavior
        }
    }

    /// <summary>Brier score: 0 = perfect calibration, 1 = perfectly wrong.
    /// Computed with code, never by eye.</summary>
    public double BrierScore()
    {
        lock (_gate)
        {
            if (_samples.Count == 0) return 0;
            return _samples.Average(s =>
            {
                double d = s.Confidence - (s.Correct ? 1 : 0);
                return d * d;
            });
        }
    }

    /// <summary>Mean claimed confidence.</summary>
    public double MeanConfidence()
    {
        lock (_gate) return _samples.Count == 0 ? 0 : _samples.Average(s => s.Confidence);
    }

    /// <summary>Actual success rate.</summary>
    public double Accuracy()
    {
        lock (_gate) return _samples.Count == 0 ? 0 : _samples.Average(s => s.Correct ? 1 : 0);
    }

    /// <summary>Plain-language calibration verdict.</summary>
    public string Report()
    {
        lock (_gate)
        {
            if (_samples.Count < 3)
                return "not enough outcomes to judge my own certainty yet";
            double brier = BrierScore();
            double gap = MeanConfidence() - Accuracy();
            string verdict = brier < 0.15 ? "my certainty is trustworthy"
                : gap > 0.12 ? "I am over-confident — I should hedge more"
                : gap < -0.12 ? "I am too timid — my guesses are better than I admit"
                : "reasonably calibrated";
            return $"brier {brier:0.00} over {Count} outcomes, " +
                   $"claimed {MeanConfidence():0.00} vs actual {Accuracy():0.00} — {verdict}";
        }
    }
}
