namespace Cognify.Core;

/// <summary>
/// FEATURE 17 — humor: a small book of short, inoffensive jokes the mind
/// can tell when asked. Deliberately a rotating book (never the same joke
/// twice in a row) rather than a generator — a small honest repertoire
/// beats confabulated jokes that land nowhere.
/// </summary>
public static class JokeBook
{
    private static readonly (string Setup, string Punchline)[] Jokes =
    {
        ("Why don't skeletons fight each other?",
         "They don't have the guts."),
        ("What do you call a bear with no teeth?",
         "A gummy bear."),
        ("Why did the scarecrow win an award?",
         "Because he was outstanding in his field."),
        ("What do you call a fish without eyes?",
         "A fsh."),
        ("Why don't eggs tell each other secrets?",
         "They would crack up."),
        ("What did the ocean say to the beach?",
         "Nothing — it just waved."),
        ("Why was the math book sad?",
         "It had too many problems."),
        ("What do you call a sleeping bull?",
         "A bulldozer."),
    };

    private static int _lastIndex = -1;

    /// <summary>The next joke, never the one just told.</summary>
    public static (string Setup, string Punchline) Next()
    {
        var index = Random.Shared.Next(Jokes.Length);
        if (Jokes.Length > 1 && index == _lastIndex)
            index = (index + 1) % Jokes.Length;
        _lastIndex = index;
        return Jokes[index];
    }

    /// <summary>True for "tell me a joke / make me laugh / something funny".</summary>
    public static bool IsJokeRequest(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var flat = text.ToLowerInvariant();
        return flat.Contains("joke") ||
               flat.Contains("make me laugh") ||
               flat.Contains("something funny") ||
               flat.Contains("be funny");
    }
}
