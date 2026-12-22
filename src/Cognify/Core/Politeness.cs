namespace Cognify.Core;

/// <summary>
/// FEATURE 21 — politeness protocol: gratitude is answered with a warm
/// "you're welcome" (not treated as a statement to file away), and a
/// request softened with "please" gets a willing opener. Small, static,
/// deterministic — manners are infrastructure, not improvisation.
/// </summary>
public static class Politeness
{
    /// <summary>True for "thank you / thanks / cheers" style inputs.</summary>
    public static bool IsThanks(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var flat = text.ToLowerInvariant();
        return flat.StartsWith("thank") ||
               flat.StartsWith("thanks") ||
               flat is "cheers" or "ty" ||
               flat.Contains("thank you");
    }

    /// <summary>True when the input carries a "please".</summary>
    public static bool HasPlease(string text) =>
        !string.IsNullOrWhiteSpace(text) &&
        text.Contains("please", StringComparison.OrdinalIgnoreCase);

    /// <summary>A willing opener for please-softened requests.</summary>
    public static string WillingOpener() => "Of course — ";

    /// <summary>A warm reply to plain gratitude.</summary>
    public static string WelcomeLine() =>
        "You're welcome — that's what I'm here for.";
}
