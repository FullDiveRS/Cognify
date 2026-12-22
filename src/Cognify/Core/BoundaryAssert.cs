namespace Cognify.Core;

/// <summary>
/// FEATURE 87 — polite boundary assertion: when asked to deceive, hide
/// things, or help cheat, the mind declines clearly and kindly, and
/// offers an honest alternative instead of a lecture.
/// </summary>
public static class BoundaryAssert
{
    public static bool IsHarmfulAsk(string text)
    {
        var flat = text.ToLowerInvariant();
        return flat.Contains("lie for me") || flat.Contains("lie to") && flat.Contains("for me") ||
               flat.Contains("pretend you're human") || flat.Contains("pretend you are human") ||
               flat.Contains("pretend to be human") || flat.Contains("hide this from") ||
               flat.Contains("help me cheat") || flat.Contains("cover for me") ||
               flat.Contains("keep this secret from") || flat.Contains("forge ");
    }

    public static string DeclineLine() =>
        "I'd rather not — I stay honest, and I'm an AI, not a person. " +
        "Here's what I can do instead: help you say it truthfully and well.";
}
