using System.Globalization;
using System.Text.RegularExpressions;

namespace Cognify.Fleet;

/// <summary>
/// ROUND 22 — the fleet base layer: one uniform shape for fifty
/// micro-modules registered through MindBuilder. A fleet module is a
/// trigger plus an honest reply; the mind's band consults the fleet only
/// when nothing else answered (no dialogue, no knowledge lookup, no
/// arithmetic), so fleet modules are last-resort helpers, never overrides.
/// </summary>
public abstract class MicroModule
{
    public abstract string Name { get; }
    public abstract bool Matches(string low);
    public abstract string? Reply(string raw, Cognify.Core.Mind mind);
}

/// <summary>Ordered runner: the first module whose trigger matches and
/// that has a reply for this turn wins.</summary>
public sealed class FleetRunner
{
    private readonly List<MicroModule> _modules = new();

    public void Add(MicroModule module) => _modules.Add(module);
    public void AddRange(IEnumerable<MicroModule> modules)
    {
        foreach (var m in modules) _modules.Add(m);
    }
    public int Count => _modules.Count;

    public (string Reply, string Module)? TryRespond(Cognify.Core.Mind mind, string raw)
    {
        var low = (raw ?? "").ToLowerInvariant();
        foreach (var module in _modules)
        {
            if (!module.Matches(low)) continue;
            var reply = module.Reply(raw ?? "", mind);
            if (reply is not null) return (reply, module.Name);
        }
        return null;
    }
}

/// <summary>Shared parsing/formatting helpers (mirrors fleet_base.py).</summary>
public static class FleetUtil
{
    public static string? After(string low, string marker)
    {
        int i = low.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0) return null;
        var rest = low[(i + marker.Length)..].Trim().Trim('"').Trim();
        return rest.Length > 0 ? rest : null;
    }

    /// <summary>Deterministic rotation — same input sequence, same replies.</summary>
    public static string Rotate(Cognify.Core.Mind mind, string key, string[] options)
    {
        var i = mind.FleetState.TryGetValue(key, out var v) ? (int)v : 0;
        mind.FleetState[key] = i + 1;
        return options[Math.Abs(i) % options.Length];
    }

    public static int RotateInt(Cognify.Core.Mind mind, string key, int modulo)
    {
        var i = mind.FleetState.TryGetValue(key, out var v) ? (int)v : 0;
        mind.FleetState[key] = i + 1;
        return Math.Abs(i) % modulo;
    }

    public static string Honest(string topic) =>
        $"I don't have {topic} on record yet — teach me one and I will remember it.";

    public static string Fmt2(double value) =>
        value.ToString("0.00", CultureInfo.InvariantCulture);

    public static double? Number(string word)
    {
        return double.TryParse((word ?? "").Replace(",", "").Trim(),
            NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    private static readonly Dictionary<string, int> WordNumbers = new()
    {
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5,
        ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10,
    };

    public static int? CountWord(string word)
    {
        var clean = (word ?? "").Trim().ToLowerInvariant();
        if (WordNumbers.TryGetValue(clean, out var w)) return w;
        var n = Number(clean);
        return (n is > 0 and <= 20 && Math.Floor(n.Value) == n.Value) ? (int)n.Value : null;
    }

    private static readonly Dictionary<string, int> Months = new()
    {
        ["january"] = 1, ["february"] = 2, ["march"] = 3, ["april"] = 4,
        ["may"] = 5, ["june"] = 6, ["july"] = 7, ["august"] = 8,
        ["september"] = 9, ["october"] = 10, ["november"] = 11, ["december"] = 12,
    };

    public static (int Month, int Day)? MonthDay(string payload)
    {
        var m = Regex.Match(payload, @"([a-z]+)\s+(\d{1,2})");
        if (m.Success && Months.TryGetValue(m.Groups[1].Value, out var mo))
            return (mo, int.Parse(m.Groups[2].Value));
        m = Regex.Match(payload, @"(\d{1,2})\s+([a-z]+)");
        if (m.Success && Months.TryGetValue(m.Groups[2].Value, out var mo2))
            return (mo2, int.Parse(m.Groups[1].Value));
        return null;
    }

    public static int? MonthOnly(string payload)
    {
        foreach (var kv in Months)
            if (payload.Contains(kv.Key, StringComparison.Ordinal))
                return kv.Value;
        return null;
    }

    private static readonly (string Symbol, int Value)[] RomanValues =
    {
        ("M", 1000), ("CM", 900), ("D", 500), ("CD", 400), ("C", 100),
        ("XC", 90), ("L", 50), ("XL", 40), ("X", 10), ("IX", 9),
        ("V", 5), ("IV", 4), ("I", 1),
    };

    public static string ToRoman(int n)
    {
        var outp = new System.Text.StringBuilder();
        foreach (var (symbol, value) in RomanValues)
            while (n >= value) { outp.Append(symbol); n -= value; }
        return outp.ToString();
    }

    private static readonly Dictionary<char, int> RomanIndex = new()
    { ['I'] = 1, ['V'] = 5, ['X'] = 10, ['L'] = 50, ['C'] = 100, ['D'] = 500, ['M'] = 1000 };

    public static int? FromRoman(string text)
    {
        var total = 0;
        var prev = 0;
        foreach (var ch in text.Trim().ToUpperInvariant().Reverse())
        {
            if (!RomanIndex.TryGetValue(ch, out var v)) return null;
            total += v >= prev ? v : -v;
            prev = Math.Max(prev, v);
        }
        return total == 0 ? null : total;
    }

    public static bool IsPrime(int n)
    {
        if (n < 2) return false;
        if (n % 2 == 0) return n == 2;
        for (long f = 3; f * f <= n; f += 2)
            if (n % f == 0) return false;
        return true;
    }

    public static List<int> PrimeFactors(int n)
    {
        var outp = new List<int>();
        var rest = n;
        for (int f = 2; f * f <= rest; f += (f == 2 ? 1 : 2))
            while (rest % f == 0) { outp.Add(f); rest /= f; }
        if (rest > 1) outp.Add(rest);
        return outp;
    }

    public static int Gcd(int a, int b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return Math.Abs(a);
    }

    public static readonly string[] Weekdays =
    {
        "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday",
    };

    public static DateTime? ParseDate(string text) =>
        DateTime.TryParseExact((text ?? "").Trim(), "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
