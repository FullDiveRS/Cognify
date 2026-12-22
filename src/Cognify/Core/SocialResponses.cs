namespace Cognify.Core;

/// <summary>
/// Rounds 15-16 social protocol: empathy for sad news, celebration for
/// good news, gracious thanks for compliments, a clean single apology when
/// corrected, and patience when the same question comes again. The social
/// band answers the FEELING of a message before its content.
/// </summary>
public static class SocialResponses
{
    // FEATURE 80 — empathy mirrors sadness.
    public static bool IsSadNews(string text)
    {
        var flat = text.ToLowerInvariant();
        return flat.Contains("i'm sad") || flat.Contains("i am sad") ||
               flat.Contains("i feel sad") || flat.Contains("upset") ||
               flat.Contains("exhausted") || flat.Contains("so tired") ||
               flat.Contains("worried") || flat.Contains("anxious") ||
               flat.Contains("stressed") || flat.Contains("had a rough") ||
               flat.Contains("i'm struggling") || flat.Contains("i am struggling");
    }

    public static string EmpathyLine() =>
        "I'm sorry — that sounds heavy. I'm here if you want to talk it through.";

    // FEATURE 81 — celebrate good news with the speaker.
    public static bool IsGoodNews(string text)
    {
        var flat = text.ToLowerInvariant();
        return flat.Contains("i passed") || flat.Contains("got the job") ||
               flat.Contains("got promoted") || flat.Contains("i won") ||
               flat.Contains("i graduated") || flat.Contains("got accepted") ||
               flat.Contains("got engaged") || flat.Contains("my birthday") ||
               flat.Contains("new job") || flat.Contains("i finished");
    }

    public static string CelebrateLine() =>
        "That's wonderful — congratulations! Well done.";

    // FEATURE 84 — a compliment is received graciously, not deflected.
    public static bool IsCompliment(string text)
    {
        var flat = text.ToLowerInvariant();
        return flat.Contains("you're smart") || flat.Contains("you are smart") ||
               flat.Contains("you're great") || flat.Contains("you're awesome") ||
               flat.Contains("you're the best") || flat.Contains("you're helpful") ||
               flat.Contains("good job") || flat.Contains("well done") ||
               flat.Contains("nice work") || flat.Contains("love your");
    }

    public static string ThanksLine() =>
        "Thank you — that's kind. I'll keep earning it.";

    // FEATURE 82 — when corrected, apologize once, cleanly, and move on.
    public static bool IsCorrection(string text)
    {
        var flat = text.ToLowerInvariant().Trim();
        return flat.StartsWith("no, ", StringComparison.Ordinal) ||
               flat.StartsWith("no ", StringComparison.Ordinal) ||
               flat.Contains("that's wrong") || flat.Contains("that is wrong") ||
               flat.Contains("you're wrong") || flat.Contains("you are wrong") ||
               flat.Contains("incorrect") || flat.Contains("not right") ||
               flat.Contains("you made a mistake") || flat.Contains("actually,");
    }

    public static string ApologyLine() =>
        "You're right — I had that wrong. Thank you for correcting me.";

    // FEATURE 83 — patience: the second pass over a question is gentler.
    public static string PatientPrefix() => "Happy to go over this again — ";
}
