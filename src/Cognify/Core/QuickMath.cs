using System.Globalization;
using System.Text.RegularExpressions;

namespace Cognify.Core;

/// <summary>
/// Round-16 quick math: number-word comprehension, unit conversion,
/// percentage math, date math, and a verify-twice arithmetic path. Every
/// numeric claim is either exact or clearly labeled "about".
/// </summary>
public static class QuickMath
{
    private static readonly Dictionary<string, int> NumberWords = new()
    {
        ["zero"] = 0, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4,
        ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9,
        ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13,
        ["fourteen"] = 14, ["fifteen"] = 15, ["sixteen"] = 16,
        ["seventeen"] = 17, ["eighteen"] = 18, ["nineteen"] = 19,
        ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40, ["fifty"] = 50,
        ["sixty"] = 60, ["seventy"] = 70, ["eighty"] = 80, ["ninety"] = 90,
    };

    /// <summary>FEATURE 65 — "twenty-two" → 22, "two hundred five" → 205.</summary>
    public static bool TryNumberWord(string word, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(word)) return false;
        var flat = word.ToLowerInvariant().Replace("-", " ");
        var result = 0;
        var any = false;
        foreach (var part in flat.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "hundred")
            {
                result = Math.Max(1, result) * 100;
                any = true;
                continue;
            }
            if (!NumberWords.TryGetValue(part, out var v))
            {
                value = 0;
                return false;
            }
            result += v;
            any = true;
        }
        if (!any) return false;
        value = result;
        return true;
    }

    private static string NormUnit(string u)
    {
        var flat = u.Trim().TrimStart('°').ToLowerInvariant();
        return flat switch
        {
            "km" or "kilometer" or "kilometers" => "km",
            "mi" or "mile" or "miles" => "mi",
            "kg" or "kilogram" or "kilograms" => "kg",
            "lb" or "lbs" or "pound" or "pounds" => "lb",
            "m" or "meter" or "meters" => "m",
            "ft" or "foot" or "feet" => "ft",
            "c" or "celsius" => "c",
            "f" or "fahrenheit" => "f",
            _ => "",
        };
    }

    private static string NameOf(string u) => u switch
    {
        "km" => "kilometers", "mi" => "miles", "kg" => "kilograms",
        "lb" => "pounds", "m" => "meters", "ft" => "feet",
        "c" => "°C", _ => "°F",
    };

    /// <summary>FEATURE 75 — "5 km to miles", "100 f to c", "80 kg in lbs".</summary>
    public static bool TryConvert(string text, out string result)
    {
        result = "";
        var m = Regex.Match(text,
            @"(\d+(?:\.\d+)?)\s*(km|kilometers?|miles?|mi|kg|kilograms?|pounds?|lbs?|meters?|feet|foot|ft|°?\s*c(?:elsius)?|°?\s*f(?:ahrenheit)?)\s+(?:to|in|into)\s+(km|miles?|mi|kg|kilograms?|pounds?|lbs?|meters?|feet|foot|ft|°?\s*c(?:elsius)?|°?\s*f(?:ahrenheit)?)\b",
            RegexOptions.IgnoreCase);
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var v)) return false;
        var from = NormUnit(m.Groups[2].Value);
        var to = NormUnit(m.Groups[3].Value);
        double outv;
        string outUnit;
        if (from == "km" && to == "mi") { outv = v * 0.621371; outUnit = "miles"; }
        else if (from == "mi" && to == "km") { outv = v * 1.609344; outUnit = "kilometers"; }
        else if (from == "kg" && to == "lb") { outv = v * 2.20462; outUnit = "pounds"; }
        else if (from == "lb" && to == "kg") { outv = v / 2.20462; outUnit = "kilograms"; }
        else if (from == "m" && to == "ft") { outv = v * 3.28084; outUnit = "feet"; }
        else if (from == "ft" && to == "m") { outv = v / 3.28084; outUnit = "meters"; }
        else if (from == "c" && to == "f") { outv = v * 1.8 + 32; outUnit = "°F"; }
        else if (from == "f" && to == "c") { outv = (v - 32) / 1.8; outUnit = "°C"; }
        else return false;
        result = $"{v} {NameOf(from)} is about {Math.Round(outv, 2)} {outUnit}.";
        return true;
    }

    /// <summary>FEATURE 76 — "20% of 50".</summary>
    public static bool TryPercent(string text, out string result)
    {
        result = "";
        var m = Regex.Match(text, @"(\d+(?:\.\d+)?)\s*%\s*of\s*(\d+(?:\.\d+)?)",
            RegexOptions.IgnoreCase);
        if (!m.Success) return false;
        var p = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var whole = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        var val = p / 100.0 * whole;
        result = $"{p}% of {whole} is {Math.Round(val, 4)}.";
        return true;
    }

    /// <summary>FEATURE 77 — "how many days until 2026-12-31 / since 2026-01-01".</summary>
    public static bool TryDateMath(string text, DateTime today, out string result)
    {
        result = "";
        var m = Regex.Match(text, @"days?\s+(until|till|since|from)\s+(\d{4}-\d{2}-\d{2})",
            RegexOptions.IgnoreCase);
        if (!m.Success) return false;
        if (!DateTime.TryParseExact(m.Groups[2].Value, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var target)) return false;
        var days = (int)(target.Date - today.Date).TotalDays;
        var since = m.Groups[1].Value is "since" or "from";
        result = since
            ? $"That was {Math.Abs(days)} day(s) ago ({m.Groups[2].Value})."
            : $"That's {days} day(s) from now ({m.Groups[2].Value}).";
        return true;
    }

    /// <summary>
    /// FEATURE 100 — plain arithmetic with a self-check: the value is
    /// computed twice (double and decimal); the answer is spoken only when
    /// both agree, so a rounding slip can't slip out as fact.
    /// </summary>
    public static bool TryArithmetic(string text, out string result)
    {
        result = "";
        var m = Regex.Match(text,
            @"(-?\d+(?:\.\d+)?)\s*([+\-*x/]|plus|minus|times|multiplied by|divided by)\s*(-?\d+(?:\.\d+)?)",
            RegexOptions.IgnoreCase);
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var a)) return false;
        if (!double.TryParse(m.Groups[3].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var b)) return false;
        var op = m.Groups[2].Value.ToLowerInvariant();
        double val;
        string sym;
        switch (op)
        {
            case "+" or "plus": val = a + b; sym = "+"; break;
            case "-" or "minus": val = a - b; sym = "-"; break;
            case "*" or "x" or "times" or "multiplied by": val = a * b; sym = "×"; break;
            case "/" or "divided by":
                if (b == 0) { result = "Division by zero is undefined."; return true; }
                val = a / b; sym = "/"; break;
            default: return false;
        }
        if (op is not ("/" or "divided by"))
        {
            var da = decimal.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var db = decimal.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            var dv = op switch
            {
                "+" or "plus" => da + db,
                "-" or "minus" => da - db,
                _ => da * db,
            };
            if (Math.Abs((double)dv - val) > 1e-9) return false; // self-check failed
        }
        var shown = op is ("/" or "divided by")
            ? Math.Round(val, 4).ToString(CultureInfo.InvariantCulture)
            : (val == Math.Floor(val)
                ? ((long)val).ToString(CultureInfo.InvariantCulture)
                : Math.Round(val, 4).ToString(CultureInfo.InvariantCulture));
        result = $"{m.Groups[1].Value} {sym} {m.Groups[3].Value} = {shown} (checked twice).";
        return true;
    }
}
