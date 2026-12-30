using System.Globalization;

namespace Cognify.Tools;

/// <summary>
/// Tells the current UTC time and date. A trivial tool, but the canonical
/// "the agent can reach beyond its own mind" example.
/// </summary>
public sealed class ClockTool : ITool
{
    /// <inheritdoc />
    public string Name => "clock";

    /// <inheritdoc />
    public string Description => "Returns the current UTC date and time.";

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Parameters => new Dictionary<string, string>();

    /// <inheritdoc />
    public IReadOnlyList<string> Triggers => new[] { "what time", "what's the time", "current time", "what date", "today's date" };

    /// <inheritdoc />
    public ToolResult Execute(ToolInvocation invocation)
    {
        var now = DateTimeOffset.UtcNow;
        return ToolResult.Ok(
            $"It is currently {now:HH:mm:ss} UTC on {now:yyyy-MM-dd} ({now:dddd}).",
            new Dictionary<string, object>
            {
                ["utc"] = now,
                ["unix"] = now.ToUnixTimeSeconds(),
                ["weekday"] = now.DayOfWeek.ToString()
            });
    }
}

/// <summary>
/// Evaluates arithmetic expressions — implemented with a real tokenizer and
/// recursive-descent parser (no string evaluation, no external dependency).
/// Supports +, -, *, /, %, parentheses, unary minus and decimal numbers.
/// </summary>
public sealed class CalculatorTool : ITool
{
    /// <inheritdoc />
    public string Name => "calculator";

    /// <inheritdoc />
    public string Description => "Evaluates an arithmetic expression, e.g. 2 + 2 * 3 or (1 + 2) / 4.";

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Parameters =>
        new Dictionary<string, string> { ["expression"] = "the arithmetic expression to evaluate" };

    /// <inheritdoc />
    public IReadOnlyList<string> Triggers => new[] { "calculate", "what is", "how much is", "compute" };

    /// <inheritdoc />
    public ToolResult Execute(ToolInvocation invocation)
    {
        var expression = invocation.Arguments.GetValueOrDefault("expression")
                         ?? ExtractExpression(invocation.RawInput);
        if (string.IsNullOrWhiteSpace(expression))
            return ToolResult.Fail("No expression given. Usage: calculate <expression>.");

        try
        {
            var parser = new Parser(expression);
            double value = parser.ParseExpression();
            parser.ExpectEnd();

            string formatted = Math.Abs(value - Math.Round(value)) < 1e-9
                ? Math.Round(value).ToString(CultureInfo.InvariantCulture)
                : value.ToString("0.######", CultureInfo.InvariantCulture);

            return ToolResult.Ok($"{expression.Trim()} = {formatted}",
                new Dictionary<string, object> { ["value"] = value, ["expression"] = expression });
        }
        catch (FormatException ex)
        {
            return ToolResult.Fail($"Could not evaluate '{expression.Trim()}': {ex.Message}");
        }
    }

    private static string ExtractExpression(string raw)
    {
        // Strip common prefixes: "calculate", "what is", "how much is", trailing "?".
        var trimmed = raw.Trim().TrimEnd('?', '!', '.');
        var text = trimmed.ToLowerInvariant();
        foreach (var prefix in new[] { "calculate ", "compute ", "what is ", "what's ", "how much is " })
            if (text.StartsWith(prefix, StringComparison.Ordinal))
                return trimmed[prefix.Length..].Trim();
        // Otherwise look for math anywhere in the sentence
        // ("Hello Yume, what is 2 + 2?" -> "2 + 2").
        return MathSniffer.FindExpression(trimmed) ?? string.Empty;
    }

    // ------------------------------------------------------------------
    // Tokenizer + recursive-descent parser
    // ------------------------------------------------------------------
    private sealed class Parser
    {
        private readonly string _input;
        private int _pos;

        /// <summary>Normalizes the input (strips spaces and thousands separators, maps × and ÷).</summary>
        public Parser(string input)
        {
            _input = input.Replace(" ", string.Empty, StringComparison.Ordinal)
                          .Replace(",", string.Empty, StringComparison.Ordinal) // 1,000 → 1000
                          .Replace("×", "*", StringComparison.Ordinal)
                          .Replace("÷", "/", StringComparison.Ordinal);
        }

        /// <summary>Parses an additive expression (terms joined by + or -).</summary>
        public double ParseExpression()
        {
            var left = ParseTerm();
            while (Peek() is '+' or '-')
            {
                char op = Advance();
                var right = ParseTerm();
                left = op == '+' ? left + right : left - right;
            }
            return left;
        }

        private double ParseTerm()
        {
            var left = ParseFactor();
            while (Peek() is '*' or '/' or '%')
            {
                char op = Advance();
                var right = ParseFactor();
                left = op switch
                {
                    '*' => left * right,
                    '/' => right == 0 ? throw new FormatException("division by zero") : left / right,
                    '%' => right == 0 ? throw new FormatException("modulo by zero") : left % right,
                    _ => left
                };
            }
            return left;
        }

        private double ParseFactor()
        {
            if (Peek() == '(')
            {
                Advance();
                var value = ParseExpression();
                if (Peek() != ')') throw new FormatException("missing closing parenthesis");
                Advance();
                return value;
            }
            if (Peek() == '-')
            {
                Advance();
                return -ParseFactor();
            }
            if (Peek() == '+') { Advance(); return ParseFactor(); }

            return ParseNumber();
        }

        private double ParseNumber()
        {
            int start = _pos;
            while (_pos < _input.Length && (char.IsDigit(_input[_pos]) || _input[_pos] == '.'))
            {
                _pos++;
            }
            if (start == _pos)
                throw new FormatException($"unexpected character '{Peek()}' at position {_pos}");
            if (!double.TryParse(_input[start.._pos], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                throw new FormatException($"invalid number '{_input[start.._pos]}'");
            return value;
        }

        /// <summary>Throws a FormatException when anything but the end of the input remains.</summary>
        public void ExpectEnd()
        {
            if (_pos < _input.Length)
                throw new FormatException($"unexpected character '{_input[_pos]}' at position {_pos}");
        }

        private char Peek() => _pos < _input.Length ? _input[_pos] : '\0';
        private char Advance() => _input[_pos++];
    }
}

/// <summary>
/// Basic text statistics: words, characters, sentences, reading time.
/// </summary>
public sealed class TextStatsTool : ITool
{
    /// <inheritdoc />
    public string Name => "text-stats";

    /// <inheritdoc />
    public string Description => "Counts words, characters, sentences and estimated reading time of a text.";

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Parameters =>
        new Dictionary<string, string> { ["text"] = "the text to analyze (defaults to the whole input)" };

    /// <inheritdoc />
    public IReadOnlyList<string> Triggers => new[] { "count words", "how many words", "text stats", "word count" };

    /// <inheritdoc />
    public ToolResult Execute(ToolInvocation invocation)
    {
        var text = invocation.Arguments.GetValueOrDefault("text") ?? invocation.RawInput;
        if (string.IsNullOrWhiteSpace(text))
            return ToolResult.Fail("No text given to analyze.");

        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var sentences = text.Split(new[] { '.', '!', '?' }, StringSplitOptions.RemoveEmptyEntries);
        int readingSeconds = (int)Math.Ceiling(words.Length / 200.0 * 60); // ~200 wpm

        return ToolResult.Ok(
            $"{words.Length} words, {text.Length} characters, {Math.Max(sentences.Length, text.Length > 0 ? 1 : 0)} sentence(s), " +
            "~" + Math.Max(1, (int)Math.Ceiling(readingSeconds / 60.0)) + " min reading time.",
            new Dictionary<string, object>
            {
                ["words"] = words.Length,
                ["characters"] = text.Length,
                ["sentences"] = Math.Max(sentences.Length, 1),
                ["readingSeconds"] = readingSeconds
            });
    }
}

/// <summary>
/// Rolls dice, flips coins and picks random numbers — ported from the
/// Python twin's "random number" built-in. An inverted range still rolls
/// (the bounds are swapped), and dice/coin phrasing picks the range for you.
/// </summary>
public sealed class RandomTool : ITool
{
    /// <inheritdoc />
    public string Name => "random number";

    /// <inheritdoc />
    public string Description => "Picks a random number in a range, rolls a die, or flips a coin.";

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Parameters =>
        new Dictionary<string, string>
        {
            ["low"] = "lowest value (default 1, optional)",
            ["high"] = "highest value (default 100, optional)"
        };

    /// <inheritdoc />
    public IReadOnlyList<string> Triggers => new[]
    {
        "random number", "pick a number", "roll a dice", "roll the dice",
        "roll a die", "flip a coin", "coin flip", "toss a coin"
    };

    /// <inheritdoc />
    public ToolResult Execute(ToolInvocation invocation)
    {
        var raw = invocation.RawInput.ToLowerInvariant();
        var random = Random.Shared;

        if (raw.Contains("dice", StringComparison.Ordinal) || raw.Contains("die", StringComparison.Ordinal))
        {
            int roll = random.Next(1, 7);
            return ToolResult.Ok($"You rolled a {roll} (d6).",
                new Dictionary<string, object> { ["value"] = roll, ["mode"] = "dice" });
        }
        if (raw.Contains("coin", StringComparison.Ordinal) || raw.Contains("flip", StringComparison.Ordinal) || raw.Contains("toss", StringComparison.Ordinal))
        {
            bool heads = random.Next(2) == 0;
            return ToolResult.Ok($"The coin landed {(heads ? "heads" : "tails")} up.",
                new Dictionary<string, object> { ["value"] = heads ? "heads" : "tails", ["mode"] = "coin" });
        }

        double low = 1, high = 100;
        var bounds = System.Text.RegularExpressions.Regex.Match(
            raw, @"(?:between|from)\s+(-?\d+(?:\.\d+)?)\s+(?:and|to)\s+(-?\d+(?:\.\d+)?)");
        if (bounds.Success)
        {
            low = double.Parse(bounds.Groups[1].Value, CultureInfo.InvariantCulture);
            high = double.Parse(bounds.Groups[2].Value, CultureInfo.InvariantCulture);
        }
        if (low > high) (low, high) = (high, low); // a guessed/inverted range still rolls

        int value = random.Next((int)Math.Ceiling(low), (int)Math.Floor(high) + 1);
        if (value < low) value = (int)Math.Ceiling(low);
        return ToolResult.Ok(
            $"Random number between {Format(low)} and {Format(high)}: {value}",
            new Dictionary<string, object> { ["value"] = value, ["low"] = low, ["high"] = high, ["mode"] = "number" });
    }

    private static string Format(double v) =>
        Math.Abs(v - Math.Round(v)) < 1e-9
            ? Math.Round(v).ToString(CultureInfo.InvariantCulture)
            : v.ToString("0.######", CultureInfo.InvariantCulture);
}

/// <summary>
/// Converts distances, weights and temperatures ("10 km in miles",
/// "100 f to c") — a faithful port of the Python twin's "unit convert"
/// built-in: same conversion table, same unit normalization, same honest
/// failures for unknown pairs.
/// </summary>
public sealed class UnitConversionTool : ITool
{
    /// <inheritdoc />
    public string Name => "unit convert";

    /// <inheritdoc />
    public string Description => "Converts lengths, weights and temperatures, e.g. '10 km in miles' or '100 f to c'.";

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Parameters =>
        new Dictionary<string, string> { ["conversion"] = "the conversion request, e.g. '10 km in miles'" };

    /// <inheritdoc />
    public IReadOnlyList<string> Triggers => new[] { "convert", "how many miles", "how many km", "in celsius", "in fahrenheit" };

    /// <inheritdoc />
    public ToolResult Execute(ToolInvocation invocation)
    {
        var text = invocation.Arguments.GetValueOrDefault("conversion") ?? invocation.RawInput;
        var found = UnitSniffer.Find(text);
        if (found is null)
            return ToolResult.Fail("No conversion found. Try e.g. '10 km in miles' or '100 f to c'.");

        var (value, from, to) = found.Value;
        try
        {
            string result = UnitSniffer.Convert(value, from, to);
            return ToolResult.Ok(result,
                new Dictionary<string, object> { ["value"] = value, ["from"] = from, ["to"] = to });
        }
        catch (FormatException ex)
        {
            return ToolResult.Fail(ex.Message);
        }
    }
}

/// <summary>
/// Finds "value unit in/to/as unit" requests and performs the conversion.
/// Mirrors the Python twin's regex and table (km/mi, kg/lb, C/F).
/// </summary>
public static class UnitSniffer
{
    private static readonly System.Text.RegularExpressions.Regex Pattern = new(
        @"(-?\d+(?:\.\d+)?)\s*(km|mi|miles?|kg|lbs?|pounds?|c|celsius|f|fahrenheit|°?c|°?f)\b.*\b(?:in|to|as)\s+(km|mi|miles?|kg|lbs?|pounds?|c|celsius|f|fahrenheit|°?c|°?f)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly Dictionary<(string, string), double> Table = new()
    {
        [("km", "mi")] = 0.621371, [("mi", "km")] = 1.609344,
        [("kg", "lb")] = 2.20462, [("lb", "kg")] = 0.453592,
    };

    /// <summary>Extracts (value, from, to) from a conversion request, or null.</summary>
    public static (double Value, string From, string To)? Find(string text)
    {
        var match = Pattern.Match(text ?? string.Empty);
        if (!match.Success) return null;
        if (!double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return null;
        return (value, Normalize(match.Groups[2].Value), Normalize(match.Groups[3].Value));
    }

    /// <summary>Normalizes a unit token ("miles" → "mi", "pounds" → "lb", "°C" → "c").</summary>
    public static string Normalize(string unit)
    {
        unit = unit.Trim().ToLowerInvariant().Replace("°", string.Empty, StringComparison.Ordinal);
        if (unit.StartsWith("mile", StringComparison.Ordinal)) return "mi";
        if (unit.StartsWith("pound", StringComparison.Ordinal)) return "lb";
        return unit[..Math.Min(2, unit.Length)];
    }

    /// <summary>
    /// Performs the conversion and formats it like the Python twin ("{v:g}").
    /// Throws FormatException for unknown pairs — never guesses.
    /// </summary>
    public static string Convert(double value, string fromUnit, string toUnit)
    {
        string f = Normalize(fromUnit), t = Normalize(toUnit);
        static string G(double v) => v.ToString("G6", CultureInfo.InvariantCulture);
        if (f == t) return $"{G(value)} {t} = {G(value)} {t}";
        if ((f == "c" && t == "f") || (f == "f" && t == "c"))
        {
            double converted = f == "c" ? value * 9 / 5 + 32 : (value - 32) * 5 / 9;
            return $"{G(value)}{f.ToUpperInvariant()} = {G(converted)}{t.ToUpperInvariant()}";
        }
        if (Table.TryGetValue((f, t), out var factor))
            return $"{G(value)} {f} = {G(value * factor)} {t}";
        throw new FormatException($"no conversion {f} -> {t}");
    }
}

/// <summary>
/// Registers the built-in tool set on a registry.
/// </summary>
public static class BuiltinTools
{
    /// <summary>Registers clock, calculator, text-stats, random-number and unit-convert on the given registry.</summary>
    public static void RegisterAll(ToolRegistry registry)
    {
        // Round 30: registration MOVED to the extras micro modules;
        // this re-assembles the same five tools from there so the
        // builder wiring and old callers keep working unchanged.
        Cognify.Core.AddonFactories.RegisterBuiltinTools(registry);
    }
}
