namespace Cognify.Core;

/// <summary>
/// FEATURE 86 — a small-talk topic book: when the speaker is bored or
/// opens with "what's up", the mind offers something concrete to talk
/// about, rotating so it never repeats back-to-back.
/// </summary>
public static class SmallTalk
{
    private static readonly string[] Topics =
    {
        "have you noticed how a good walk resets a stuck thought?",
        "what's something small that made your day better recently?",
        "if you could learn one skill overnight, which would you pick?",
        "is there a place you keep meaning to revisit?",
        "what's the last thing that made you laugh out loud?",
        "do you have a song that reliably changes your mood?",
    };

    private static int _cursor;

    public static bool IsSmallTalkOpen(string text)
    {
        var flat = text.ToLowerInvariant().Trim();
        return flat.Contains("i'm bored") || flat.Contains("im bored") ||
               flat.Contains("what's up") || flat.Contains("whats up") ||
               flat.Contains("let's chat") || flat.Contains("entertain me") ||
               flat.Contains("talk to me");
    }

    /// <summary>The next small-talk opener (rotating, never repeated back-to-back).</summary>
    public static string Next()
    {
        var topic = Topics[_cursor % Topics.Length];
        _cursor++;
        return "Happy to chat — " + topic;
    }
}
