using System.Text.RegularExpressions;

namespace Cognify.Fleet;

/// <summary>
/// ROUND 22 — fleet modules 1-16: word tables, world tables and text
/// tricks. All content is real, checked reference material; unknown
/// payloads get the honest fallback (mirror of fleet_text.py).
/// </summary>
public class FleetRhymeModule : MicroModule
{
    public override string Name => "rhyme-book";
    private static readonly Dictionary<string, string[]> Rhymes = new()
    {
        ["cat"] = new[] { "hat", "mat", "sat", "bat" },
        ["night"] = new[] { "light", "right", "sight", "bright" },
        ["day"] = new[] { "play", "say", "way", "stay" },
        ["star"] = new[] { "far", "car", "bar" },
        ["love"] = new[] { "above", "dove" },
        ["sun"] = new[] { "fun", "run", "one" },
        ["tree"] = new[] { "free", "see", "sea" },
        ["cake"] = new[] { "bake", "lake", "make", "take" },
    };
    public override bool Matches(string low) => low.Contains("rhyme with");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var word = FleetUtil.After(raw.ToLowerInvariant(), "rhyme with ");
        if (word is null) return null;
        var clean = word.Trim();
        return Rhymes.TryGetValue(clean, out var got)
            ? $"{string.Join(", ", got)} rhyme with {clean}."
            : FleetUtil.Honest($"rhymes for '{clean}'");
    }
}

public class FleetOppositeModule : MicroModule
{
    public override string Name => "opposite-book";
    private static readonly Dictionary<string, string> Opp = new()
    {
        ["hot"] = "cold", ["cold"] = "hot", ["big"] = "small", ["small"] = "big",
        ["fast"] = "slow", ["slow"] = "fast", ["up"] = "down", ["down"] = "up",
        ["happy"] = "sad", ["sad"] = "happy", ["day"] = "night", ["night"] = "day",
        ["open"] = "closed", ["black"] = "white", ["white"] = "black",
        ["loud"] = "quiet", ["quiet"] = "loud", ["early"] = "late", ["late"] = "early",
    };
    public override bool Matches(string low) => low.Contains("opposite of");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var word = FleetUtil.After(raw.ToLowerInvariant(), "opposite of ");
        if (word is null) return null;
        var clean = word.Trim(' ', '.', '?', '!');
        return Opp.TryGetValue(clean, out var got)
            ? $"The opposite of {clean} is {got}."
            : FleetUtil.Honest($"an opposite for '{clean}'");
    }
}

public class FleetSynonymModule : MicroModule
{
    public override string Name => "synonym-book";
    private static readonly Dictionary<string, string[]> Syn = new()
    {
        ["happy"] = new[] { "glad", "joyful", "cheerful" },
        ["sad"] = new[] { "unhappy", "down", "blue" },
        ["big"] = new[] { "large", "huge", "enormous" },
        ["small"] = new[] { "little", "tiny", "petite" },
        ["fast"] = new[] { "quick", "rapid", "swift" },
        ["smart"] = new[] { "clever", "bright", "sharp" },
        ["angry"] = new[] { "mad", "furious", "cross" },
        ["tired"] = new[] { "sleepy", "weary", "drained" },
    };
    public override bool Matches(string low) => low.Contains("another word for");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var word = FleetUtil.After(raw.ToLowerInvariant(), "another word for ");
        if (word is null) return null;
        var clean = word.Trim(' ', '.', '?', '!');
        return Syn.TryGetValue(clean, out var got)
            ? $"{clean} - try {string.Join(", ", got)}."
            : FleetUtil.Honest($"synonyms for '{clean}'");
    }
}

public class FleetTranslateModule : MicroModule
{
    public override string Name => "translator";
    private static readonly Dictionary<string, Dictionary<string, string>> Words = new()
    {
        ["hello"] = new() { ["spanish"] = "hola", ["french"] = "bonjour", ["german"] = "hallo", ["italian"] = "ciao" },
        ["thank you"] = new() { ["spanish"] = "gracias", ["french"] = "merci", ["german"] = "danke", ["italian"] = "grazie" },
        ["cat"] = new() { ["spanish"] = "gato", ["french"] = "chat", ["german"] = "katze", ["italian"] = "gatto" },
        ["dog"] = new() { ["spanish"] = "perro", ["french"] = "chien", ["german"] = "hund", ["italian"] = "cane" },
        ["water"] = new() { ["spanish"] = "agua", ["french"] = "eau", ["german"] = "wasser", ["italian"] = "acqua" },
        ["friend"] = new() { ["spanish"] = "amigo", ["french"] = "ami", ["german"] = "freund", ["italian"] = "amico" },
        ["yes"] = new() { ["spanish"] = "sí", ["french"] = "oui", ["german"] = "ja", ["italian"] = "sì" },
        ["good night"] = new() { ["spanish"] = "buenas noches", ["french"] = "bonne nuit", ["german"] = "gute nacht", ["italian"] = "buonanotte" },
    };
    public override bool Matches(string low) =>
        low.Contains("how do you say") && low.Contains(" in ");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), "how do you say ");
        if (payload is null) return null;
        var cut = payload.LastIndexOf(" in ", StringComparison.Ordinal);
        if (cut < 0) return null;
        var phrase = payload[..cut].Trim();
        var lang = payload[(cut + 4)..].Trim(' ', '.', '?', '!');
        var got = Words.TryGetValue(phrase, out var table) ? table.GetValueOrDefault(lang) : null;
        return got is null
            ? FleetUtil.Honest($"'{phrase}' in {lang}")
            : $"'{phrase}' in {lang} is {got}.";
    }
}

public class FleetAcronymMeaningModule : MicroModule
{
    public override string Name => "acronym-meanings";
    private static readonly Dictionary<string, string> Meanings = new()
    {
        ["nasa"] = "National Aeronautics and Space Administration",
        ["laser"] = "Light Amplification by Stimulated Emission of Radiation",
        ["radar"] = "Radio Detection and Ranging",
        ["ram"] = "Random Access Memory", ["cpu"] = "Central Processing Unit",
        ["url"] = "Uniform Resource Locator", ["wifi"] = "Wireless Fidelity",
        ["gif"] = "Graphics Interchange Format", ["atm"] = "Automated Teller Machine",
        ["gps"] = "Global Positioning System",
    };
    public override bool Matches(string low) =>
        low.Contains("stand for") && low.Contains("what does");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), "what does ");
        if (payload is null || !payload.Contains(" stand for")) return null;
        var word = payload.Split(" stand for")[0].Trim(' ', '.', '?', '!');
        return Meanings.TryGetValue(word, out var got)
            ? $"{word.ToUpperInvariant()} stands for {got}."
            : FleetUtil.Honest($"what '{word.ToUpperInvariant()}' stands for");
    }
}

public class FleetCapitalCityModule : MicroModule
{
    public override string Name => "capital-cities";
    private static readonly Dictionary<string, string> Capitals = new()
    {
        ["france"] = "Paris", ["japan"] = "Tokyo", ["italy"] = "Rome",
        ["spain"] = "Madrid", ["germany"] = "Berlin", ["canada"] = "Ottawa",
        ["australia"] = "Canberra", ["brazil"] = "Brasilia", ["egypt"] = "Cairo",
        ["kenya"] = "Nairobi", ["india"] = "New Delhi", ["norway"] = "Oslo",
    };
    public override bool Matches(string low) => low.Contains("capital of");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var country = FleetUtil.After(raw.ToLowerInvariant(), "capital of ");
        if (country is null) return null;
        country = char.ToUpperInvariant(country.Trim(" .?!".ToCharArray())[0]) +
                  country.Trim(" .?!".ToCharArray())[1..];
        return Capitals.TryGetValue(country.ToLowerInvariant(), out var got)
            ? $"The capital of {country} is {got}."
            : FleetUtil.Honest($"the capital of '{country}'");
    }
}

public class FleetCurrencyModule : MicroModule
{
    public override string Name => "currency-book";
    private static readonly Dictionary<string, string> Currency = new()
    {
        ["japan"] = "the yen", ["france"] = "the euro", ["germany"] = "the euro",
        ["italy"] = "the euro", ["spain"] = "the euro", ["usa"] = "the US dollar",
        ["united states"] = "the US dollar", ["uk"] = "the pound sterling",
        ["britain"] = "the pound sterling", ["india"] = "the rupee",
        ["brazil"] = "the real", ["kenya"] = "the shilling", ["norway"] = "the krone",
    };
    public override bool Matches(string low) =>
        low.Contains("currency of") || low.Contains("currency in");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var country = FleetUtil.After(raw.ToLowerInvariant(), "currency of ")
                   ?? FleetUtil.After(raw.ToLowerInvariant(), "currency in ");
        if (country is null) return null;
        country = country.Trim(" .?!".ToCharArray());
        country = char.ToUpperInvariant(country[0]) + country[1..];
        return Currency.TryGetValue(country.ToLowerInvariant(), out var got)
            ? $"{country} uses {got}."
            : FleetUtil.Honest($"the currency of '{country}'");
    }
}

public class FleetLanguageModule : MicroModule
{
    public override string Name => "language-book";
    private static readonly Dictionary<string, string> Lang = new()
    {
        ["brazil"] = "Portuguese", ["japan"] = "Japanese", ["france"] = "French",
        ["germany"] = "German", ["italy"] = "Italian", ["spain"] = "Spanish",
        ["egypt"] = "Arabic", ["kenya"] = "Swahili and English",
        ["india"] = "Hindi and English", ["china"] = "Mandarin Chinese",
        ["norway"] = "Norwegian", ["canada"] = "English and French",
    };
    public override bool Matches(string low) =>
        low.Contains("what language") && (low.Contains("speak in") || low.Contains("spoken in"));
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var marker = low.Contains("speak in ") ? "speak in " : "spoken in ";
        var country = FleetUtil.After(low, marker);
        if (country is null) return null;
        country = country.Trim(" .?!".ToCharArray());
        country = char.ToUpperInvariant(country[0]) + country[1..];
        return Lang.TryGetValue(country.ToLowerInvariant(), out var got)
            ? $"They speak {got} in {country}."
            : FleetUtil.Honest($"the language of '{country}'");
    }
}

public class FleetEmojiModule : MicroModule
{
    public override string Name => "emoji-book";
    private static readonly Dictionary<string, string> Emoji = new()
    {
        ["coffee"] = "☕", ["rain"] = "🌧️", ["sun"] = "☀️", ["cat"] = "🐱",
        ["dog"] = "🐶", ["book"] = "📚", ["heart"] = "❤️", ["pizza"] = "🍕",
        ["music"] = "🎵", ["fire"] = "🔥", ["moon"] = "🌙", ["flower"] = "🌸",
        ["plane"] = "✈️", ["car"] = "🚗", ["bicycle"] = "🚲", ["ghost"] = "👻",
    };
    public override bool Matches(string low) => low.Contains("emoji for");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var word = FleetUtil.After(raw.ToLowerInvariant(), "emoji for ");
        if (word is null) return null;
        var clean = word.Trim(" .?!".ToCharArray());
        return Emoji.TryGetValue(clean, out var got)
            ? $"{clean} {got}"
            : FleetUtil.Honest($"an emoji for '{clean}'");
    }
}

public class FleetZodiacModule : MicroModule
{
    public override string Name => "zodiac-book";
    private static readonly (int Month, int Day, string Sign)[] Starts =
    {
        (1, 20, "Aquarius"), (2, 19, "Pisces"), (3, 21, "Aries"), (4, 20, "Taurus"),
        (5, 21, "Gemini"), (6, 21, "Cancer"), (7, 23, "Leo"), (8, 23, "Virgo"),
        (9, 23, "Libra"), (10, 23, "Scorpio"), (11, 22, "Sagittarius"), (12, 22, "Capricorn"),
    };
    public override bool Matches(string low) => low.Contains("zodiac sign for");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), "zodiac sign for ");
        if (payload is null) return null;
        var md = FleetUtil.MonthDay(payload);
        if (md is null)
            return "Give me the birthday like 'march 15' and I will name the sign.";
        var sign = "Capricorn"; // the wrap-around window: Dec 22 through Jan 19
        foreach (var (m, d, name) in Starts)
            if (md.Value.Month > m || (md.Value.Month == m && md.Value.Day >= d))
                sign = name;
        return $"Born {payload.Trim()} - that makes a {sign}.";
    }
}

public class FleetBirthstoneModule : MicroModule
{
    public override string Name => "birthstone-book";
    private static readonly Dictionary<int, string> Stones = new()
    {
        [1] = "garnet", [2] = "amethyst", [3] = "aquamarine", [4] = "diamond",
        [5] = "emerald", [6] = "pearl", [7] = "ruby", [8] = "peridot",
        [9] = "sapphire", [10] = "opal", [11] = "topaz", [12] = "turquoise",
    };
    public override bool Matches(string low) => low.Contains("birthstone for");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), "birthstone for ");
        if (payload is null) return null;
        var month = FleetUtil.MonthOnly(payload);
        return month is null
            ? "Name a month and I will name its birthstone."
            : $"The birthstone for month {month} is the {Stones[month.Value]}.";
    }
}

public class FleetColorMixModule : MicroModule
{
    public override string Name => "color-mixing";
    private static readonly string[] Colors =
        { "red", "blue", "yellow", "green", "white", "black", "orange", "purple", "pink" };
    private static readonly Dictionary<string, string> Mix = new()
    {
        ["black|blue"] = "navy", ["black|white"] = "gray", ["blue|green"] = "teal",
        ["blue|red"] = "purple", ["green|red"] = "brown", ["red|white"] = "pink",
        ["red|yellow"] = "orange",
    };
    private static string Key(string a, string b)
    {
        var pair = new[] { a, b }.OrderBy(x => x, StringComparer.Ordinal);
        return string.Join("|", pair);
    }
    public override bool Matches(string low) =>
        low.Contains("what do") && low.Contains(" and ") &&
        Colors.Any(c => low.Contains(c));
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), "what do ");
        if (payload is null || !payload.Contains(" and ")) return null;
        var parts = payload.Split(" and ", 2);
        var a = parts[0].Trim();
        var b = parts[1].Trim(' ', '.', '?', '!');
        if (b.EndsWith(" make")) b = b[..^5].Trim();
        return Mix.TryGetValue(Key(a, b), out var got)
            ? $"{char.ToUpperInvariant(a[0]) + a[1..]} and {b} make {got}."
            : FleetUtil.Honest($"what {a} and {b} make together");
    }
}

public class FleetMetaphorModule : MicroModule
{
    public override string Name => "metaphor-book";
    private static readonly Dictionary<string, string> Meta = new()
    {
        ["love"] = "a fire that warms and burns", ["time"] = "a river that only flows one way",
        ["life"] = "a journey with no map", ["memory"] = "an attic that keeps what matters",
        ["hope"] = "a light left on in the window", ["anger"] = "a storm that passes if you let it",
        ["learning"] = "a garden you keep weeding", ["trust"] = "a bridge built one plank at a time",
    };
    public override bool Matches(string low) => low.Contains("metaphor for");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var word = FleetUtil.After(raw.ToLowerInvariant(), "metaphor for ");
        if (word is null) return null;
        var clean = word.Trim(" .?!".ToCharArray());
        return Meta.TryGetValue(clean, out var got)
            ? $"{clean} is {got}."
            : FleetUtil.Honest($"a metaphor for '{clean}'");
    }
}

public class FleetSimileModule : MicroModule
{
    public override string Name => "simile-book";
    private static readonly Dictionary<string, string> Simile = new()
    {
        ["brave"] = "as brave as a lion", ["quiet"] = "as quiet as a falling leaf",
        ["fast"] = "as fast as a startled hare", ["stubborn"] = "as stubborn as a mule",
        ["busy"] = "as busy as a bee", ["calm"] = "as calm as deep water",
        ["bright"] = "as bright as a struck match", ["slow"] = "as slow as honey in winter",
    };
    public override bool Matches(string low) => low.Contains("simile for");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var word = FleetUtil.After(raw.ToLowerInvariant(), "simile for ");
        if (word is null) return null;
        var clean = word.Trim(" .?!".ToCharArray());
        return Simile.TryGetValue(clean, out var got) ? $"{got}." : FleetUtil.Honest($"a simile for '{clean}'");
    }
}

public class FleetMorseModule : MicroModule
{
    public override string Name => "morse-code";
    private static readonly Dictionary<char, string> Morse = new()
    {
        ['a'] = ".-", ['b'] = "-...", ['c'] = "-.-.", ['d'] = "-..", ['e'] = ".",
        ['f'] = "..-.", ['g'] = "--.", ['h'] = "....", ['i'] = "..", ['j'] = ".---",
        ['k'] = "-.-", ['l'] = ".-..", ['m'] = "--", ['n'] = "-.", ['o'] = "---",
        ['p'] = ".--.", ['q'] = "--.-", ['r'] = ".-.", ['s'] = "...", ['t'] = "-",
        ['u'] = "..-", ['v'] = "...-", ['w'] = ".--", ['x'] = "-..-", ['y'] = "-.--",
        ['z'] = "--..", ['0'] = "-----", ['1'] = ".----", ['2'] = "..---",
        ['3'] = "...--", ['4'] = "....-", ['5'] = ".....", ['6'] = "-....",
        ['7'] = "--...", ['8'] = "---..", ['9'] = "----.",
    };
    public override bool Matches(string low) =>
        low.Contains("morse") && low.Contains(" for ");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), " for ");
        if (payload is null) return null;
        var word = payload.Trim(' ', '.', '?', '!', '"', '\'');
        if (word.Length == 0 || word.Any(ch => ch != ' ' && !Morse.ContainsKey(ch)))
            return "Morse works for letters A-Z and digits 0-9 - give me one of those.";
        var coded = string.Join(" ", word.Where(ch => ch != ' ').Select(ch => Morse[ch]));
        return $"{word.ToUpperInvariant()} in morse is {coded} ";
    }
}

public class FleetSpellingModule : MicroModule
{
    public override string Name => "spelling-bee";
    private static readonly Dictionary<string, int> NumberWords = new()
    {
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5,
        ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10,
    };
    public override bool Matches(string low) =>
        low.StartsWith("spell ") || low.Contains("spell the word");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var word = FleetUtil.After(low, "spell the word ") ?? FleetUtil.After(low, "spell ");
        if (word is null) return null;
        word = word.Trim(' ', '.', '?', '!', '"', '\'');
        if (!word.All(char.IsLetter))
            return "Give me a single word and I will spell it letter by letter.";
        var n = NumberWords.GetValueOrDefault(word, word.Length);
        return $"{char.ToUpperInvariant(word[0]) + word[1..]}: {string.Join("-", word.Select(c => c.ToString()))} - {n} letters.";
    }
}
