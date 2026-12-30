namespace Cognify.Core;

/// <summary>
/// FEATURE 25 — the idiom handler: a literal-minded system answers "break
/// a leg" with anatomy, so idioms get explicit treatment. The table maps
/// common idioms to their meaning. Two behaviors: an idiom MEANING question
/// ("what does break a leg mean") is answered directly; an idiom appearing
/// in ordinary text gets a brief "(I know that idiom — it means …)" note,
/// so the mind never silently takes it literally.
/// </summary>
public static class IdiomTable
{
    private static readonly (string Phrase, string Meaning)[] Idioms =
    {
        ("break a leg", "good luck"),
        ("piece of cake", "something very easy"),
        ("spill the beans", "reveal the secret"),
        ("hit the books", "start studying hard"),
        ("under the weather", "feeling slightly ill"),
        ("raining cats and dogs", "raining very heavily"),
        ("the ball is in your court", "it is your decision now"),
        ("once in a blue moon", "very rarely"),
        ("cost an arm and a leg", "very expensive"),
        ("let the cat out of the bag", "reveal a secret by accident"),
        ("bite the bullet", "face something painful bravely"),
        ("hit the nail on the head", "describe a problem exactly"),
    };

    /// <summary>The first idiom found in the text, or null.</summary>
    public static (string Phrase, string Meaning)? Find(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var flat = text.ToLowerInvariant();
        foreach (var idiom in Idioms)
            if (flat.Contains(idiom.Phrase, StringComparison.Ordinal))
                return idiom;
        return null;
    }

    /// <summary>True when the text ASKS what an idiom means.</summary>
    public static bool IsMeaningQuestion(string text, out (string Phrase, string Meaning) hit)
    {
        hit = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var found = Find(text);
        if (found is null) return false;
        var tokens = Emotions.MoodEngine.Tokenize(text);
        bool asksMeaning = tokens.Take(4).Any(t => t is "what" or "mean" or "means" or "define")
            || tokens.Contains("mean") || tokens.Contains("means")
            || text.Contains("what does", StringComparison.OrdinalIgnoreCase);
        if (asksMeaning) hit = found.Value;
        return asksMeaning;
    }

    /// <summary>The note appended when an idiom shows up in ordinary text.</summary>
    public static string Note((string Phrase, string Meaning) idiom) =>
        $"(I know that idiom — '{idiom.Phrase}' means {idiom.Meaning})";
}
