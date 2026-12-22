namespace Cognify.Core;

/// <summary>
/// FEATURE 60 — language recognition on common greetings: the mind
/// greets back in kind and names the language, honestly noting that it
/// mostly speaks English.
/// </summary>
public static class LanguageBook
{
    private static readonly (string Phrase, string Language, string Greeting)[] Table =
    {
        ("hola", "Spanish", "¡Hola"),
        ("bonjour", "French", "Bonjour"),
        ("salut", "French", "Salut !"),
        ("hallo", "German", "Hallo"),
        ("guten tag", "German", "Guten Tag"),
        ("ciao", "Italian", "Ciao"),
        ("olá", "Portuguese", "Olá!"),
        ("你好", "Chinese", "你好"),
        ("こんにちは", "Japanese", "こんにちは"),
        ("안녕하세요", "Korean", "안녕하세요!"),
    };

    /// <summary>Returns null when the text is not a known greeting.</summary>
    public static string? Recognize(string text)
    {
        var flat = text.Trim().ToLowerInvariant();
        if (flat.Length > 40) return null;
        foreach (var (phrase, language, greeting) in Table)
        {
            if (flat == phrase || flat.StartsWith(phrase + " ") ||
                flat.StartsWith(phrase + ",") || flat.StartsWith(phrase + "!"))
                return $"{greeting} — I caught that: {language}, right? I mostly speak English, but I'm listening.";
        }
        return null;
    }
}
