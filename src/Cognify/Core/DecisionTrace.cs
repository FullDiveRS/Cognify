namespace Cognify.Core;

/// <summary>
/// FEATURE 45 — the decision trace: a compact, honest record of how the
/// last reply came to be. Which path produced it (trained dialogue, a
/// module, a built-in, or the fallback), what was recalled, how confident
/// the mind was, what mood it was in. Asking "why did you say that?"
/// renders the previous cycle's trace — introspection as bookkeeping, so
/// the answer is grounded in what actually happened, not invented.
/// </summary>
public sealed class DecisionTrace
{
    /// <summary>Which mechanism produced the reply.</summary>
    public string Source { get; set; } = "unknown";

    /// <summary>Confidence the mind claimed for the reply.</summary>
    public double Confidence { get; set; }

    /// <summary>The response style that won.</summary>
    public string StyleName { get; set; } = "unknown";

    /// <summary>How many memories surfaced during the cycle.</summary>
    public int Recalled { get; set; }

    /// <summary>The mood word at decision time.</summary>
    public string Mood { get; set; } = "steady";

    /// <summary>First words of the stimulus that drove the cycle.</summary>
    public string Stimulus { get; set; } = "";

    /// <summary>Any extras: fired reminder, typo folds, morphology.</summary>
    public string? Note { get; set; }

    /// <summary>Turns a trace into the reply for "why did you say that?".</summary>
    public string Render() =>
        $"my last reply came from the {Source} (style {StyleName}, confidence {Confidence:0.00}) " +
        $"while feeling {Mood}, with {Recalled} memory surface{(Recalled == 1 ? "" : "s")} " +
        $"— you said: {Truncate(Stimulus, 50)}" +
        (Note is null ? "" : $"; also: {Note}");

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + "...";
}
