using System.Globalization;

namespace Cognify.Fleet;

/// <summary>
/// ROUND 22 — fleet modules 17-38: text transforms, numbers and dates.
/// Every answer is computed, never guessed (mirror of fleet_calc.py).
/// </summary>
public class FleetLeetModule : MicroModule
{
    public override string Name => "leetspeak";
    private static readonly Dictionary<char, char> Map =
        new() { ['a'] = '4', ['e'] = '3', ['i'] = '1', ['o'] = '0', ['s'] = '5', ['t'] = '7' };
    public override bool Matches(string low) => low.Contains("in leetspeak");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var payload = FleetUtil.After(low, "say ") ?? FleetUtil.After(low, "leetspeak for ");
        if (payload is null) return null;
        var word = payload.Split(" in leetspeak")[0].Trim(' ', '.', '?', '!');
        if (!word.All(char.IsLetter))
            return "Leetspeak works on plain words - letters only.";
        return $"{word} in leetspeak: {new string(word.Select(ch => Map.GetValueOrDefault(ch, ch)).ToArray())}";
    }
}

public class FleetPigLatinModule : MicroModule
{
    public override string Name => "pig-latin";
    public override bool Matches(string low) =>
        low.Contains("pig latin") && low.Contains(" for ");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), "pig latin for ");
        if (payload is null) return null;
        var outp = new List<string>();
        foreach (var word in payload.Trim(' ', '.', '?', '!').Split(' '))
        {
            if (!word.All(char.IsLetter)) { outp.Add(word); continue; }
            if ("aeiou".Contains(word[0])) outp.Add(word + "way");
            else
            {
                var cluster = 0;
                while (cluster < word.Length && !"aeiou".Contains(word[cluster])) cluster++;
                outp.Add(word[cluster..] + word[..cluster] + "ay");
            }
        }
        return "Pig latin: " + string.Join(" ", outp);
    }
}

public class FleetBackwardsModule : MicroModule
{
    public override string Name => "backwards";
    public override bool Matches(string low) =>
        low.Contains("backwards") && (low.Contains("say ") || low.Contains("spell "));
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var payload = FleetUtil.After(low, "say ") ?? FleetUtil.After(low, "spell ");
        if (payload is null) return null;
        var word = payload.Split(" backwards")[0].Trim(' ', '.', '?', '!');
        if (word.Length == 0) return null;
        return $"{word} backwards is {new string(word.Reverse().ToArray())}.";
    }
}

public class FleetAcronymizeModule : MicroModule
{
    public override string Name => "acronym-maker";
    public override bool Matches(string low) =>
        (low.Contains("acronym for") || low.Contains("make an acronym")) &&
        !low.Contains("stand for");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var payload = FleetUtil.After(low, "acronym for ") ?? FleetUtil.After(low, "make an acronym of ");
        if (payload is null) return null;
        var words = payload.Trim(' ', '.', '?', '!').Split(' ').Where(w => w.All(char.IsLetter)).ToList();
        if (words.Count < 2)
            return "Give me a phrase of two or more words and I will build the acronym.";
        return $"The acronym for that phrase is {new string(words.Select(w => char.ToUpperInvariant(w[0])).ToArray())}.";
    }
}

public class FleetLetterCountModule : MicroModule
{
    public override string Name => "letter-counter";
    public override bool Matches(string low) =>
        low.Contains("how many letters in") || low.Contains("how many letters are in");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var payload = FleetUtil.After(low, "how many letters are in ")
                   ?? FleetUtil.After(low, "how many letters in ");
        if (payload is null) return null;
        var word = payload.Trim(" .?!".ToCharArray());
        var letters = word.Count(char.IsLetter);
        return $"'{word}' has {letters} letters.";
    }
}

public class FleetWordCountModule : MicroModule
{
    public override string Name => "word-counter";
    public override bool Matches(string low) =>
        low.Contains("how many words in") || low.Contains("how many words are in");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var payload = FleetUtil.After(low, "how many words are in ")
                   ?? FleetUtil.After(low, "how many words in ");
        if (payload is null) return null;
        var count = payload.Trim(" .?!".ToCharArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        return $"That is {count} word{(count != 1 ? "s" : "")}.";
    }
}

public class FleetPalindromeModule : MicroModule
{
    public override string Name => "palindrome-check";
    public override bool Matches(string low) =>
        low.Contains("palindrome") && low.Contains("is ");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), "is ");
        if (payload is null || !payload.Contains(" a palindrome")) return null;
        var word = payload.Split(" a palindrome")[0].Trim(" .?!".ToCharArray());
        if (word.Length == 0) return null;
        var flat = new string(word.ToLowerInvariant().Where(char.IsLetter).ToArray());
        var verdict = flat.Length > 0 && flat == new string(flat.Reverse().ToArray()) ? "yes" : "not";
        return $"'{word}' is {verdict} a palindrome - {word} reversed reads {new string(flat.Reverse().ToArray())}.";
    }
}

public class FleetPluralizeModule : MicroModule
{
    public override string Name => "pluralizer";
    private static readonly Dictionary<string, string> Irregular = new()
    {
        ["child"] = "children", ["person"] = "people", ["foot"] = "feet",
        ["tooth"] = "teeth", ["mouse"] = "mice", ["goose"] = "geese", ["leaf"] = "leaves",
    };
    public override bool Matches(string low) => low.Contains("plural of");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var word = FleetUtil.After(raw.ToLowerInvariant(), "plural of ");
        if (word is null) return null;
        word = word.Trim(" .?!".ToCharArray()).ToLowerInvariant();
        if (Irregular.TryGetValue(word, out var got))
            return $"The plural of {word} is {got}.";
        string plural;
        if (word.EndsWith("s") || word.EndsWith("x") || word.EndsWith("z") ||
            word.EndsWith("ch") || word.EndsWith("sh")) plural = word + "es";
        else if (word.EndsWith("y") && word.Length > 1 && !"aeiou".Contains(word[^2]))
            plural = word[..^1] + "ies";
        else plural = word + "s";
        return $"The plural of {word} is {plural}.";
    }
}

public class FleetShoutModule : MicroModule
{
    public override string Name => "shouter";
    public override bool Matches(string low) =>
        low.StartsWith("shout ") || low.Contains("shout this:");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var payload = FleetUtil.After(low, "shout this:") ?? FleetUtil.After(low, "shout ");
        return payload is null ? null : payload.Trim().ToUpperInvariant() + "!";
    }
}

public class FleetWhisperModule : MicroModule
{
    public override string Name => "whisperer";
    public override bool Matches(string low) =>
        low.StartsWith("whisper ") || low.Contains("whisper this:");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var payload = FleetUtil.After(low, "whisper this:") ?? FleetUtil.After(low, "whisper ");
        return payload is null ? null : "... " + payload.Trim().ToLowerInvariant() + ".";
    }
}

public class FleetReadingTimeModule : MicroModule
{
    public override string Name => "reading-time";
    public override bool Matches(string low) =>
        low.Contains("reading time for") || low.Contains("how long to read");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var payload = FleetUtil.After(low, "reading time for ") ?? FleetUtil.After(low, "how long to read ");
        if (payload is null) return null;
        var words = payload.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        var minutes = Math.Max(1, (int)Math.Round(words / 200.0));
        return $"{words} words - about {minutes} minute{(minutes != 1 ? "s" : "")} at reading speed.";
    }
}

public class FleetRomanModule : MicroModule
{
    public override string Name => "roman-numerals";
    public override bool Matches(string low) =>
        low.Contains("roman numeral") || (low.Contains(" in numbers") && low.Contains("what is"));
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var payload = FleetUtil.After(low, "roman numeral for ");
        if (payload is not null)
        {
            var n = FleetUtil.Number(payload.Trim(" .?!".ToCharArray()));
            if (n is > 0 and < 4000 && Math.Floor(n.Value) == n.Value)
                return $"{(int)n.Value} is {FleetUtil.ToRoman((int)n.Value)} in roman numerals.";
            return "Roman numerals work from 1 to 3999 here.";
        }
        payload = FleetUtil.After(low, "what is ");
        if (payload is not null && payload.Contains(" in numbers"))
        {
            var roman = payload.Split(" in numbers")[0].Trim(" .?!".ToCharArray());
            var value = FleetUtil.FromRoman(roman);
            if (value is not null) return $"{roman.ToUpperInvariant()} is {value} in numbers.";
        }
        return null;
    }
}

public class FleetBinaryModule : MicroModule
{
    public override string Name => "binary";
    public override bool Matches(string low) =>
        low.Contains("binary") || (low.Contains(" in decimal") && low.Contains("what is"));
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var payload = FleetUtil.After(low, "binary for ") ?? FleetUtil.After(low, "binary of ");
        if (payload is not null)
        {
            var n = FleetUtil.Number(payload.Trim(" .?!".ToCharArray()));
            if (n is >= 0 and < 2147483647 && Math.Floor(n.Value) == n.Value)
                return $"{(int)n.Value} in binary is {Convert.ToString((int)n.Value, 2)}.";
        }
        payload = FleetUtil.After(low, "what is ");
        if (payload is not null && payload.Contains(" in decimal"))
        {
            var bits = payload.Split(" in decimal")[0].Trim(" .?!".ToCharArray());
            if (bits.Length > 0 && bits.All(ch => ch is '0' or '1'))
                return $"{bits} in decimal is {Convert.ToInt64(bits, 2)}.";
        }
        return null;
    }
}

public class FleetPrimeModule : MicroModule
{
    public override string Name => "prime-check";
    public override bool Matches(string low) =>
        low.Contains("prime") &&
        low.Split(' ', '?', '.', '!').Any(t => FleetUtil.Number(t.Trim(" .?!".ToCharArray())) is not null);
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        if (low.Contains("factors of"))
        {
            var payload = FleetUtil.After(low, "factors of ");
            var n = payload is null ? null : FleetUtil.Number(payload.Trim(" .?!".ToCharArray()));
            if (n is null || Math.Floor(n.Value) != n.Value || n < 2)
                return "Give me a whole number of 2 or more and I will factor it.";
            var parts = FleetUtil.PrimeFactors((int)n.Value);
            var shown = string.Join(" × ", parts);
            return $"{(int)n.Value} = {shown}{(parts.Count == 1 ? " (prime)" : "")}";
        }
        var numbers = low.Split(' ', '?', '.', '!')
            .Select(t => FleetUtil.Number(t.Trim(" .?!".ToCharArray())))
            .Where(v => v is not null && Math.Floor(v.Value) == v.Value).ToList();
        if (numbers.Count == 0) return null;
        var value = (int)numbers[^1]!.Value;
        return $"{value} is{(FleetUtil.IsPrime(value) ? " " : " not ")}a prime number.";
    }
}

public class FleetGcdLcmModule : MicroModule
{
    public override string Name => "gcd-lcm";
    public override bool Matches(string low) =>
        (low.Contains("gcd of") || low.Contains("lcm of")) && low.Contains(" and ");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var marker = low.Contains("gcd of ") ? "gcd of " : "lcm of ";
        var payload = FleetUtil.After(low, marker);
        if (payload is null || !payload.Contains(" and ")) return null;
        var parts = payload.Split(" and ", 2);
        var a = FleetUtil.Number(parts[0].Trim());
        var b = FleetUtil.Number(parts[1].Trim(" .?!".ToCharArray()));
        if (a is null || b is null || Math.Floor(a.Value) != a.Value || Math.Floor(b.Value) != b.Value)
            return "Give me two whole numbers.";
        var g = FleetUtil.Gcd((int)a.Value, (int)b.Value);
        if (marker.StartsWith("gcd"))
            return $"The greatest common divisor of {(int)a.Value} and {(int)b.Value} is {g}.";
        var lcm = g == 0 ? 0 : Math.Abs((int)a.Value * (int)b.Value) / g;
        return $"The least common multiple of {(int)a.Value} and {(int)b.Value} is {lcm}.";
    }
}

public class FleetPercentModule : MicroModule
{
    public override string Name => "percent-of";
    public override bool Matches(string low) =>
        low.Contains("what percent of") && low.Contains(" is ");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), "what percent of ");
        if (payload is null || !payload.Contains(" is ")) return null;
        var parts = payload.Split(" is ", 2);
        var total = FleetUtil.Number(parts[0].Trim());
        var part = FleetUtil.Number(parts[1].Trim(" .?!".ToCharArray()));
        if (total is null or 0 || part is null)
            return "Give me two numbers, like 'what percent of 120 is 30'.";
        var pct = FleetUtil.Fmt2(part.Value / total.Value * 100).TrimEnd('0').TrimEnd('.');
        return $"{FleetUtil.Fmt2(part.Value)} is {pct}% of {FleetUtil.Fmt2(total.Value)}.";
    }
}

public class FleetTipModule : MicroModule
{
    public override string Name => "tip-calc";
    public override bool Matches(string low) =>
        low.Contains("tip") && low.Contains("percent");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var on = FleetUtil.After(low, "tip on a ") ?? FleetUtil.After(low, "tip on ") ?? "";
        var first = on.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        var bill = FleetUtil.Number(first.Trim(" .?!".ToCharArray()));
        double? pct = null;
        if (low.Contains(" percent"))
        {
            var before = low.Split(" percent")[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (before.Length > 0) pct = FleetUtil.Number(before[^1]);
        }
        if (bill is null || pct is null)
            return "Try 'tip on a 40 dollar bill at 15 percent'.";
        var tip = bill.Value * pct.Value / 100.0;
        var pctShown = Math.Floor(pct.Value) == pct.Value
            ? ((int)pct.Value).ToString(CultureInfo.InvariantCulture) : pct.Value.ToString(CultureInfo.InvariantCulture);
        return $"On {FleetUtil.Fmt2(bill.Value)}, a {pctShown}% tip is {FleetUtil.Fmt2(tip)} - total {FleetUtil.Fmt2(bill.Value + tip)}.";
    }
}

public class FleetSplitModule : MicroModule
{
    public override string Name => "split-bill";
    public override bool Matches(string low) =>
        low.Contains("split") && low.Contains(" between ");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), "split ");
        if (payload is null || !payload.Contains(" between ")) return null;
        var parts = payload.Split(" between ", 2);
        var total = FleetUtil.Number(parts[0].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "");
        int? people = null;
        foreach (var tok in parts[1].Replace("?", "").Replace(",", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            people = FleetUtil.CountWord(tok.Trim(" .?!".ToCharArray()));
            if (people is not null) break;
        }
        if (total is null || people is null)
            return "Try 'split 90 dollars between 4 people'.";
        return $"{FleetUtil.Fmt2(total.Value)} between {people} is {FleetUtil.Fmt2(total.Value / people.Value)} each.";
    }
}

public class FleetAgeModule : MicroModule
{
    public override string Name => "age-from-year";
    public override bool Matches(string low) => low.Contains("born in");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), "born in ");
        if (payload is null) return null;
        var year = FleetUtil.Number(payload.Trim(" .?!".ToCharArray()).Split(' ').Last());
        if (year is < 1900 or > 2100) return null;
        var now = DateTime.UtcNow.Year;
        return $"Born in {(int)year.Value} - that turns {now - (int)year.Value} in {now}.";
    }
}

public class FleetWeekdayModule : MicroModule
{
    public override string Name => "weekday-of";
    public override bool Matches(string low) =>
        low.Contains("weekday") || low.Contains("what day of the week");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var day = raw.Split(' ', '?', '.')
            .Select(tok => FleetUtil.ParseDate(tok.Trim(" .?!".ToCharArray())))
            .FirstOrDefault(d => d is not null);
        if (day is null)
            return "Give me a date like 2024-01-01 and I will name the weekday.";
        return $"{day.Value:yyyy-MM-dd} was a {FleetUtil.Weekdays[(int)day.Value.DayOfWeek == 0 ? 6 : (int)day.Value.DayOfWeek - 1]}.";
    }
}

public class FleetDaysBetweenModule : MicroModule
{
    public override string Name => "days-between";
    public override bool Matches(string low) =>
        low.Contains("days between") && low.Contains(" and ");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var dates = raw.Split(' ')
            .Select(tok => FleetUtil.ParseDate(tok.Trim(" .?!".ToCharArray())))
            .Where(d => d is not null).Select(d => d!.Value).ToList();
        if (dates.Count < 2)
            return "Give me two dates, like 'days between 2024-01-01 and 2024-03-01'.";
        var span = Math.Abs((dates[1] - dates[0]).Days);
        return $"That is {span} days from {dates[0]:yyyy-MM-dd} to {dates[1]:yyyy-MM-dd}.";
    }
}

public class FleetTodayModule : MicroModule
{
    public override string Name => "date-today";
    public override bool Matches(string low) =>
        low.Contains("date today") || low.Contains("today's date");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var today = DateTime.UtcNow.Date;
        return $"Today is {today:yyyy-MM-dd} (a {FleetUtil.Weekdays[((int)today.DayOfWeek + 6) % 7]}).";
    }
}
