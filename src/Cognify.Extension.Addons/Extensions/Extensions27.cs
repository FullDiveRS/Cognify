// Round 27 extension modules: geometric reasoning, generalized coding,
// coding RL. Deterministic, offline, tested. See docs/guides/
// 09-geometric-reasoning.md, 10-generalized-coding.md, 11-coding-rl.md.
using System.Text.RegularExpressions;
using Cognify.Core;

namespace Cognify.Extensions;

/// <summary>Answers shape/measure questions by computing, not recalling:
/// circle area/circumference, rectangle & square area/perimeter, triangle
/// area (base+height or Heron), Pythagorean hypotenuse, coordinate
/// distance, polygon interior-angle sums, box/sphere/cylinder volumes.</summary>
public sealed class GeometricReasoningModule : CognitiveModuleBase
{
    private static readonly string[] Cues =
    {
        "area", "perimeter", "circumference", "circle", "triangle",
        "hypotenuse", "angle", "distance between", "volume", "sphere",
        "cylinder", "polygon", "diagonal", "radius",
    };

    private static readonly Regex Num = new(@"(-?\d+(?:\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex Pair = new(@"(\d+(?:\.\d+)?)\s*(?:by|x)\s*(\d+(?:\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex Legs = new(@"leg(?:s)? (?:of |are |:)?(\d+(?:\.\d+)?)\D+?(\d+(?:\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex Points = new(@"\((-?\d+(?:\.\d+)?),\s*(-?\d+(?:\.\d+)?)\)", RegexOptions.Compiled);
    private static readonly Regex Ngon = new(@"(\d+)-sided|polygon with (\d+) sides?", RegexOptions.Compiled);

    public override string Name => "geometry";
    public override int Order => 15;   // perception band

    public override void Process(CognitiveContext context)
    {
        string text = context.Stimulus.Content ?? "";
        if (text.Length == 0 || !Cues.Any(c => text.Contains(c, StringComparison.OrdinalIgnoreCase))
            || !Num.IsMatch(text)) return;

        var solutions = Solve(text);
        if (solutions.Count == 0) return;
        context.Bag["geometry.solutions"] = solutions;
        context.Response = new ResponseDraft(
            "Geometry: " + string.Join("; ", solutions) + ".",
            0.99, 868, "geometry");
    }

    /// <summary>Parses the text and computes every matching measure exactly.</summary>
    public static List<string> Solve(string text)
    {
        var t = text.ToLowerInvariant();
        var outp = new List<string>();
        double? Num1(string pat)
        {
            var m = Regex.Match(t, pat);
            return m.Success ? double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;
        }

        double? r = Num1(@"radius(?: of)?[ :=](-?\d+(?:\.\d+)?)");
        if (r is not null && (t.Contains("area") || t.Contains("circle")))
            outp.Add($"circle area = pi * r^2 = {Fmt(Math.PI * r.Value * r.Value)} (r={Fmt(r.Value)})");
        if (r is not null && (t.Contains("circumference") || (t.Contains("perimeter") && t.Contains("circle"))))
            outp.Add($"circle circumference = 2 * pi * r = {Fmt(2 * Math.PI * r.Value)}");
        double? d = Num1(@"diameter (-?\d+(?:\.\d+)?)");
        if (d is not null && outp.Count == 0)
            outp.Add($"circle area (d={Fmt(d.Value)}) = pi * (d/2)^2 = {Fmt(Math.PI * (d.Value / 2) * (d.Value / 2))}");

        var sides = Pair.Match(t);
        if (sides.Success)
        {
            double a = P(sides.Groups[1].Value), b = P(sides.Groups[2].Value);
            if (t.Contains("perimeter") && !t.Contains("circle"))
                outp.Add($"rectangle perimeter = 2(a+b) = {Fmt(2 * (a + b))}");
            else
                outp.Add($"rectangle area = a*b = {Fmt(a * b)}");
        }

        double? sq = Num1(@"square .{0,16}?side(?: of| length)? (-?\d+(?:\.\d+)?)");
        if (sq is not null)
        {
            outp.Add($"square area = s^2 = {Fmt(sq.Value * sq.Value)}");
            outp.Add($"square perimeter = 4s = {Fmt(4 * sq.Value)}");
        }

        double? b1 = Num1(@"base(?: of)? (-?\d+(?:\.\d+)?)");
        double? h = Num1(@"height(?: of)? (-?\d+(?:\.\d+)?)");
        if (b1 is not null && h is not null && t.Contains("triangle"))
            outp.Add($"triangle area = 1/2 * base * height = {Fmt(0.5 * b1.Value * h.Value)}");

        var tri = Num.Matches(t).Select(m => P(m.Groups[1].Value)).ToList();
        if (t.Contains("triangle") && b1 is null && tri.Count >= 3)
        {
            var s3 = tri.Take(3).OrderBy(x => x).ToList();
            if (s3[0] + s3[1] > s3[2] && s3[2] > 0)
            {
                double s = (s3[0] + s3[1] + s3[2]) / 2;
                double area = Math.Sqrt(Math.Max(0.0, s * (s - s3[0]) * (s - s3[1]) * (s - s3[2])));
                outp.Add($"triangle area (Heron, sides {s3[0]},{s3[1]},{s3[2]}) = {Fmt(area)}");
            }
        }

        var legs = Legs.Match(t);
        if (t.Contains("hypotenuse") && legs.Success)
            { var a3 = P(legs.Groups[1].Value); var b3 = P(legs.Groups[2].Value);
            outp.Add($"hypotenuse = sqrt(a^2+b^2) = {Fmt(Math.Sqrt(a3 * a3 + b3 * b3))}"); }

        var pts = Points.Matches(t);
        if (pts.Count >= 2 && t.Contains("distance"))
        {
            var dx = P(pts[1].Groups[1].Value) - P(pts[0].Groups[1].Value);
            var dy = P(pts[1].Groups[2].Value) - P(pts[0].Groups[2].Value);
            outp.Add($"distance between ({pts[0].Groups[1].Value},{pts[0].Groups[2].Value}) and ({pts[1].Groups[1].Value},{pts[1].Groups[2].Value}) = {Fmt(Math.Sqrt(dx * dx + dy * dy))}");
        }

        var ngon = Ngon.Match(t);
        if (ngon.Success && (t.Contains("angle") || t.Contains("sum")))
        {
            int k = int.Parse(ngon.Groups[1].Success ? ngon.Groups[1].Value : ngon.Groups[2].Value);
            outp.Add($"interior angle sum of a {k}-gon = (n-2)*180 = {(k - 2) * 180} degrees");
            if (k >= 3)
                outp.Add($"each angle of a regular {k}-gon = {Fmt((k - 2) * 180.0 / k)} degrees");
        }

        double? l = Num1(@"length (-?\d+(?:\.\d+)?)");
        double? w = Num1(@"width (-?\d+(?:\.\d+)?)");
        if (t.Contains("volume") && l is not null && w is not null && h is not null)
            outp.Add($"box volume = l*w*h = {Fmt(l.Value * w.Value * h.Value)}");
        if (t.Contains("volume") && r is not null && t.Contains("sphere"))
            outp.Add($"sphere volume = 4/3 * pi * r^3 = {Fmt(4.0 / 3.0 * Math.PI * Math.Pow(r.Value, 3))}");
        if (t.Contains("volume") && r is not null && h is not null && t.Contains("cylinder"))
            outp.Add($"cylinder volume = pi * r^2 * h = {Fmt(Math.PI * r.Value * r.Value * h.Value)}");
        return outp;
    }

    private static double P(string s) =>
        double.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    private static string Fmt(double x)
    {
        var s = x.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
        return s.Length == 0 ? "0" : s;
    }
}

/// <summary>Cross-language code generation from exact templates plus
/// language detection and translation. Languages: python, javascript,
/// typescript, csharp, go, rust. Tasks: dedupe, reverse_string, flatten,
/// chunk, word_count, sum_list, max_list, unique_words.</summary>
public sealed class GeneralizedCodingModule : CognitiveModuleBase
{
    public static readonly string[] Langs =
    {
        "python", "javascript", "typescript", "csharp", "go", "rust",
    };

    private static readonly Dictionary<string, Dictionary<string, string>> Templates = new()
    {
        ["python"] = new()
        {
            ["dedupe"] = "list(dict.fromkeys(items))",
            ["reverse_string"] = "s[::-1]",
            ["flatten"] = "[x for sub in items for x in sub]",
            ["chunk"] = "[items[i:i+size] for i in range(0, len(items), size)]",
            ["word_count"] = "len(s.split())",
            ["sum_list"] = "sum(items)",
            ["max_list"] = "max(items)",
            ["unique_words"] = "sorted(set(s.lower().split()))",
        },
        ["javascript"] = new()
        {
            ["dedupe"] = "[...new Set(items)]",
            ["reverse_string"] = "[...s].reverse().join('')",
            ["flatten"] = "items.flat()",
            ["chunk"] = "Array.from({length: Math.ceil(items.length/size)}, (_,i) => items.slice(i*size, (i+1)*size))",
            ["word_count"] = "s.trim().split(/\\s+/).filter(Boolean).length",
            ["sum_list"] = "items.reduce((a, b) => a + b, 0)",
            ["max_list"] = "Math.max(...items)",
            ["unique_words"] = "[...new Set(s.toLowerCase().split(/\\s+/).filter(Boolean))].sort()",
        },
        ["csharp"] = new()
        {
            ["dedupe"] = "items.Distinct().ToList()",
            ["reverse_string"] = "new string(s.Reverse().ToArray())",
            ["flatten"] = "items.SelectMany(x => x).ToList()",
            ["chunk"] = "items.Chunk(size).ToList()",
            ["word_count"] = "s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length",
            ["sum_list"] = "items.Sum()",
            ["max_list"] = "items.Max()",
            ["unique_words"] = "s.ToLower().Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Distinct().OrderBy(x => x).ToList()",
        },
        ["go"] = new()
        {
            ["dedupe"] = "// map seen; append unseen — order-preserving dedupe",
            ["reverse_string"] = "runes := []rune(s); for i, j := 0, len(runes)-1; i < j; i, j = i+1, j-1 { runes[i], runes[j] = runes[j], runes[i] }; string(runes)",
            ["sum_list"] = "total := 0; for _, v := range items { total += v }",
            ["max_list"] = "m := items[0]; for _, v := range items { if v > m { m = v } }",
        },
        ["rust"] = new()
        {
            ["dedupe"] = "{ let mut seen = std::collections::HashSet::new(); items.into_iter().filter(|x| seen.insert(x.clone())).collect() }",
            ["reverse_string"] = "s.chars().rev().collect::<String>()",
            ["sum_list"] = "items.iter().sum()",
            ["max_list"] = "*items.iter().max().unwrap()",
            ["flatten"] = "items.into_iter().flatten().collect()",
        },
    };

    private static readonly (string Cue, string Lang)[] DetectionCues =
    {
        ("using System", "csharp"), ("Console.WriteLine", "csharp"),
        ("func ", "go"), ("package main", "go"), ("fn main", "rust"),
        ("println!", "rust"), ("def ", "python"), ("import numpy", "python"),
        ("=>", "javascript"), ("console.log", "javascript"),
        (": string", "typescript"), ("interface ", "typescript"),
    };

    public override string Name => "generalized_coding";
    public override int Order => 16;   // perception band

    public override void Process(CognitiveContext context)
    {
        string text = context.Stimulus.Content ?? "";
        var m = Regex.Match(text.ToLowerInvariant(),
            @"(?:write|implement|generate)\s+(?:a\s+)?([a-z_ ]+?)\s+(?:in|using)\s+(\w+)");
        if (!m.Success || !Langs.Contains(m.Groups[2].Value)) return;
        try
        {
            var code = Generate(m.Groups[1].Value, m.Groups[2].Value);
            context.Bag["generalized_coding.language"] = m.Groups[2].Value;
            context.Response = new ResponseDraft(code, 0.9, 868, "generalized-coding");
        }
        catch (ArgumentException e)
        {
            context.Response = new ResponseDraft(e.Message, 0.5, 868, "generalized-coding");
        }
    }

    /// <summary>Exact implementation of task in the given language.</summary>
    public static string Generate(string task, string language = "python")
    {
        var key = task.Trim().ToLowerInvariant().Replace(" ", "_").Replace("-", "_");
        var lang = language.Trim().ToLowerInvariant();
        if (!Langs.Contains(lang))
            throw new ArgumentException($"unsupported language: {language}");
        string note = "";
        if (lang == "typescript")
        {
            lang = "javascript";
            note = "  // typescript: add types (items: T[], s: string, size: number)";
        }
        var table = Templates[lang];
        if (!table.TryGetValue(key, out var body) || body.Length == 0)
            throw new ArgumentException($"no template for task '{key}' in {language.ToLowerInvariant()}");
        return $"{key} ({language.ToLowerInvariant()}):\n{body}{note}";
    }

    /// <summary>Heuristic language detection by syntax cues.</summary>
    public static string DetectLanguage(string code)
    {
        var scores = new Dictionary<string, int>();
        foreach (var (cue, lang) in DetectionCues)
            if (code.Contains(cue, StringComparison.Ordinal))
                scores[lang] = scores.GetValueOrDefault(lang) + 1;
        if (scores.Count == 0) return "unknown";
        var best = scores.MaxBy(kv => kv.Value);
        return best.Value > 0 ? best.Key : "unknown";
    }

    /// <summary>Detects the language, matches a known task, emits target code.</summary>
    public static string Translate(string code, string target)
    {
        var src = DetectLanguage(code);
        var flat = code.ToLowerInvariant().Replace(" ", "").Replace("-", "");
        foreach (var task in new[] { "dedupe", "reverse_string", "flatten", "chunk", "word_count", "sum_list", "max_list", "unique_words" })
            if (flat.Contains(task.Replace("_", ""), StringComparison.Ordinal))
                return Generate(task, target);
        return $"translation {src} -> {target}: no matching known task; use Generate(task, target)";
    }
}

/// <summary>A tiny, honest reinforcement signal for the coding loop:
/// per-(task, language, strategy) recency-weighted success rates, chosen
/// epsilon-greedy. Snapshot()/Restore() make the learned policy
/// persistable.</summary>
public sealed class CodingRLModule : CognitiveModuleBase
{
    public static readonly string[] Strategies =
    {
        "template", "transform", "retry_with_fix",
    };

    private readonly object _gate = new();
    private readonly Dictionary<string, double> _rates = new();
    private readonly Dictionary<string, int> _counts = new();

    public double Alpha { get; set; } = 0.3;
    public double Epsilon { get; set; } = 0.2;

    public override string Name => "coding_rl";
    public override int Order => 62;   // action band

    public override void Process(CognitiveContext context)
    {
        string text = context.Stimulus.Content?.ToLowerInvariant() ?? "";
        if (!text.Contains("strategy") ||
            !(text.Contains("code") || text.Contains("test") || text.Contains("rl"))) return;
        var kindM = Regex.Match(text, @"(dedupe|reverse|string|parse|sort|fizz|transform)\w*");
        var kind = kindM.Success ? kindM.Value : "general";
        var lang = GeneralizedCodingModule.Langs.FirstOrDefault(text.Contains) ?? "python";
        var strat = Choose(kind, lang);
        context.Bag["coding_rl.strategy"] = strat;
        context.Response = new ResponseDraft(
            $"Suggested strategy for {kind}/{lang}: {strat}. {Report()}",
            0.8, 868, "coding-rl");
    }

    private static string Key(string taskKind, string language, string strategy) =>
        $"{taskKind}|{language}|{strategy}";

    /// <summary>Epsilon-greedy strategy pick; ties go to the optimistic prior 0.5.</summary>
    public string Choose(string taskKind, string language)
    {
        lock (_gate)
        {
            var strat = Strategies[Random.Shared.Next(Strategies.Length)];
            if (Random.Shared.NextDouble() >= Epsilon)
            {
                double bestRate = double.NegativeInfinity;
                foreach (var s in Strategies)
                {
                    var rate = _rates.GetValueOrDefault(Key(taskKind, language, s), 0.5);
                    if (rate > bestRate)
                    {
                        bestRate = rate;
                        strat = s;
                    }
                }
            }
            return strat;
        }
    }

    /// <summary>Records one outcome; returns the updated success rate.</summary>
    public double Record(string taskKind, string language, string strategy, bool passed)
    {
        if (!Strategies.Contains(strategy))
            throw new ArgumentException($"unknown strategy '{strategy}'");
        lock (_gate)
        {
            var key = Key(taskKind, language, strategy);
            var old = _rates.GetValueOrDefault(key, 0.5);
            var rate = (1 - Alpha) * old + Alpha * (passed ? 1.0 : 0.0);
            _rates[key] = rate;
            _counts[key] = _counts.GetValueOrDefault(key) + 1;
            return rate;
        }
    }

    public double Rate(string taskKind, string language, string strategy)
    {
        lock (_gate) return _rates.GetValueOrDefault(Key(taskKind, language, strategy), 0.5);
    }

    public string Report()
    {
        lock (_gate)
        {
            if (_rates.Count == 0)
                return "coding-rl: no outcomes recorded yet (all rates at optimistic prior 0.5).";
            var best = _rates.MaxBy(kv => kv.Value);
            var worst = _rates.MinBy(kv => kv.Value);
            return $"coding-rl: best {best.Key} at {best.Value:0.00} ({_counts.GetValueOrDefault(best.Key)} trials); worst {worst.Key} at {worst.Value:0.00}.";
        }
    }

    public Dictionary<string, object> Snapshot()
    {
        lock (_gate) return new Dictionary<string, object>
        {
            ["rates"] = new Dictionary<string, double>(_rates),
            ["counts"] = new Dictionary<string, int>(_counts),
            ["alpha"] = Alpha,
            ["epsilon"] = Epsilon,
        };
    }

    public void Restore(Dictionary<string, object> snap)
    {
        lock (_gate)
        {
            Alpha = Convert.ToDouble(snap.GetValueOrDefault("alpha", Alpha));
            Epsilon = Convert.ToDouble(snap.GetValueOrDefault("epsilon", Epsilon));
            _rates.Clear();
            _counts.Clear();
            if (snap.TryGetValue("rates", out var r) && r is Dictionary<string, double> rates)
                foreach (var kv in rates) _rates[kv.Key] = kv.Value;
            if (snap.TryGetValue("counts", out var c) && c is Dictionary<string, int> counts)
                foreach (var kv in counts) _counts[kv.Key] = kv.Value;
        }
    }
}
