using System.Globalization;
using System.Text.RegularExpressions;
using Cognify.Core;

namespace Cognify.DataAnalytics;

/// <summary>
/// Data analytics &amp; research: turns tables and text corpora into
/// findings. Pure BCL: CSV/TSV parsing with delimiter sniffing, per-column
/// statistics, Pearson correlations, least-squares regression with r²,
/// z-score outliers, histograms — plus a frequency-keyed summarizer for
/// research-style documents.
/// </summary>
public sealed class DataAnalyticsModule : CognitiveModuleBase
{
    private static readonly Regex Triggers = new(
        @"\b(analyz\w*|statistic\w*|correlation|regression|outlier\w*|trend\w*|mean|average|summar(y|ize|ise)\b|insight\w*|dataset|data set)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const double OutlierZ = 2.5;
    private const int HistogramBins = 8;
    private const int SummarySentences = 3;

    /// <inheritdoc />
    public override string Name => "data_analytics";

    /// <inheritdoc />
    public override int Order => 17;   // perception band

    /// <inheritdoc />
    public override void Process(CognitiveContext context)
    {
        string text = context.Stimulus.Content ?? "";
        if (text.Length == 0 || !Triggers.IsMatch(text)) return;

        var table = ParseTable(text);
        if (table.Count >= 2)
        {
            var report = AnalyzeTable(text);
            context.Bag["data_analytics.report"] = report;
            context.Response = new ResponseDraft(DescribeTable(report), TableConfidence(report), 864, "data-analytics");
            return;
        }
        var summary = SummarizeText(text);
        if (summary.Summary.Length == 0) return;
        context.Bag["data_analytics.summary"] = summary;
        context.Response = new ResponseDraft(
            $"Document: {summary.Words} words, {summary.Sentences} sentences. " +
            $"Key terms: {string.Join(", ", summary.Keywords.Take(6))}. " +
            $"Summary: {summary.Summary}", 0.65, 864, "data-research");
    }

    // ------------------------------------------------------------------ tables
    /// <summary>Sniffs the delimiter and parses the best-fitting dialect into
    /// a header row plus data rows (chatter around the table is trimmed).</summary>
    public static List<string[]> ParseTable(string text)
    {
        string body = TableBody(text);
        if (body.Trim().Length == 0) return [];
        List<string[]>? best = null;
        foreach (string delim in new[] { ",", "\t", ";", "|" })
        {
            List<string[]> rows;
            try
            {
                rows = ParseDelimited(body, delim);
            }
            catch
            {
                continue;
            }
            if (rows.Count < 2) continue;
            int modal = rows.Select(r => r.Length).GroupBy(w => w).OrderByDescending(g => g.Count()).First().Key;
            if (modal < 2) continue;
            rows = rows.Where(r => r.Length == modal).ToList();
            if (rows.Count < 2) continue;
            if (best is null || rows[0].Length > best[0].Length) best = rows;
        }
        return best ?? [];
    }

    private static string TableBody(string text)
    {
        var fence = Regex.Match(text, "```[a-zA-Z]*\\n(.*?)```", RegexOptions.Singleline);
        return fence.Success ? fence.Groups[1].Value.Trim() : text.Trim();
    }

    private static List<string[]> ParseDelimited(string body, string delim)
    {
        // RFC-4180-ish split: quoted cells may contain delimiters and newlines.
        var rows = new List<string[]>();
        var cell = new System.Text.StringBuilder();
        var row = new List<string>();
        bool quoted = false;
        for (int i = 0; i < body.Length; i++)
        {
            char ch = body[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < body.Length && body[i + 1] == '"') { cell.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else cell.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == delim[0]) { row.Add(cell.ToString().Trim()); cell.Clear(); }
            else if (ch == '\n' || ch == '\r')
            {
                if (ch == '\r' && i + 1 < body.Length && body[i + 1] == '\n') i++;
                if (row.Count > 0 || cell.Length > 0)
                {
                    row.Add(cell.ToString().Trim());
                    rows.Add([.. row]);
                    row.Clear();
                    cell.Clear();
                }
            }
            else cell.Append(ch);
        }
        if (row.Count > 0 || cell.Length > 0)
        {
            row.Add(cell.ToString().Trim());
            rows.Add([.. row]);
        }
        return rows;
    }

    /// <summary>Full table analysis: stats per column, correlations,
    /// regression of the last numeric column on the first, outliers, histograms.</summary>
    public static Dictionary<string, object> AnalyzeTable(string text)
    {
        var rows = ParseTable(text);
        if (rows.Count < 2) return new() { ["error"] = "no table found (need a header plus at least one row)" };
        var header = rows[0].Select(h => h.Trim()).ToArray();
        var data = rows.Skip(1).ToList();
        var stats = Enumerable.Range(0, header.Length).Select(c => ColumnStats(header, data, c)).ToList();
        var numeric = stats.Select((s, i) => (s, i)).Where(p => p.s.Kind == "numeric").ToList();

        var correlations = new List<(string A, string B, double R)>();
        for (int a = 0; a < numeric.Count; a++)
        for (int b = a + 1; b < numeric.Count; b++)
        {
            var xs = NumericColumn(data, numeric[a].i);
            var ys = NumericColumn(data, numeric[b].i);
            correlations.Add((header[numeric[a].i], header[numeric[b].i], Pearson(xs, ys)));
        }

        var regression = new Dictionary<string, object>();
        if (numeric.Count >= 2 && numeric[0].i != numeric[^1].i)
        {
            var (slope, intercept, r2) = LinearRegression(
                NumericColumn(data, numeric[0].i), NumericColumn(data, numeric[^1].i));
            regression["target"] = header[numeric[^1].i];
            regression["predictor"] = header[numeric[0].i];
            regression["slope"] = slope;
            regression["intercept"] = intercept;
            regression["r_squared"] = r2;
        }

        var outliers = new Dictionary<string, List<int>>();
        foreach (var (s, i) in numeric)
        {
            var found = FindOutliers(NumericColumn(data, i));
            if (found.Count > 0) outliers[s.Name] = found.Select(p => p.Index).ToList();
        }

        return new Dictionary<string, object>
        {
            ["rows"] = data.Count,
            ["columns"] = header.Length,
            ["stats"] = stats,
            ["correlations"] = correlations,
            ["regression"] = regression,
            ["outliers"] = outliers,
        };
    }

    /// <summary>Descriptive statistics for one column.</summary>
    public static ColumnReport ColumnStats(string[] header, List<string[]> rows, int col)
    {
        string name = col < header.Length ? header[col] : $"col{col}";
        var values = rows.Where(r => col < r.Length && r[col].Trim().Length > 0)
            .Select(r => r[col].Trim()).ToList();
        var report = new ColumnReport { Name = name, Count = values.Count, Missing = rows.Count - values.Count, Unique = values.Distinct().Count() };
        if (values.Count == 0) { report.Kind = "empty"; return report; }
        var numbers = values.Select(TryNumber).Where(v => v is not null).Select(v => v!.Value).ToList();
        if (numbers.Count >= Math.Max(1, values.Count / 2))
        {
            report.Kind = "numeric";
            report.Mean = numbers.Average();
            var ordered = numbers.OrderBy(v => v).ToList();
            int mid = ordered.Count / 2;
            report.Median = ordered.Count % 2 == 1 ? ordered[mid] : (ordered[mid - 1] + ordered[mid]) / 2;
            report.Std = numbers.Count > 1
                ? Math.Sqrt(numbers.Sum(v => (v - report.Mean) * (v - report.Mean)) / (numbers.Count - 1))
                : 0;
            report.Minimum = ordered[0];
            report.Maximum = ordered[^1];
        }
        else
        {
            report.Kind = "text";
            report.TopValues = values.GroupBy(v => v)
                .OrderByDescending(g => g.Count()).Take(5)
                .Select(g => (g.Key, g.Count())).ToList();
        }
        return report;
    }

    /// <summary>Pearson correlation in [-1, 1] (0 when undefined).</summary>
    public static double Pearson(IReadOnlyList<double> xs, IReadOnlyList<double> ys)
    {
        int n = Math.Min(xs.Count, ys.Count);
        if (n < 2) return 0;
        double mx = xs.Take(n).Average(), my = ys.Take(n).Average();
        double cov = 0, sxx = 0, syy = 0;
        for (int i = 0; i < n; i++)
        {
            double dx = xs[i] - mx, dy = ys[i] - my;
            cov += dx * dy; sxx += dx * dx; syy += dy * dy;
        }
        if (sxx <= 1e-12 || syy <= 1e-12) return 0;
        return Math.Clamp(cov / Math.Sqrt(sxx * syy), -1.0, 1.0);
    }

    /// <summary>Least-squares fit ys = slope*x + intercept; returns (slope, intercept, r²).</summary>
    public static (double Slope, double Intercept, double RSquared) LinearRegression(
        IReadOnlyList<double> xs, IReadOnlyList<double> ys)
    {
        int n = Math.Min(xs.Count, ys.Count);
        if (n < 2) return (0, 0, 0);
        double mx = xs.Take(n).Average(), my = ys.Take(n).Average();
        double sxy = 0, sxx = 0;
        for (int i = 0; i < n; i++) { sxy += (xs[i] - mx) * (ys[i] - my); sxx += (xs[i] - mx) * (xs[i] - mx); }
        double slope = sxx > 1e-12 ? sxy / sxx : 0;
        return (slope, my - slope * mx, Pearson(xs, ys) * Pearson(xs, ys));
    }

    /// <summary>Indices whose z-score exceeds 2.5.</summary>
    public static List<(int Index, double Value)> FindOutliers(IReadOnlyList<double> values, double z = OutlierZ)
    {
        if (values.Count < 4) return [];
        double mean = values.Average();
        double std = Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / values.Count);
        if (std <= 1e-12) return [];
        var found = new List<(int, double)>();
        for (int i = 0; i < values.Count; i++)
            if (Math.Abs((values[i] - mean) / std) > z) found.Add((i, values[i]));
        return found;
    }

    private static List<double> NumericColumn(List<string[]> rows, int col) =>
        rows.Where(r => col < r.Length).Select(r => TryNumber(r[col]))
            .Where(v => v is not null).Select(v => v!.Value).ToList();

    private static double? TryNumber(string cell)
    {
        string cleaned = cell.Trim().Replace(",", "").Replace("%", "").Replace("$", "");
        if (cleaned.Length == 0 || cleaned is "na" or "n/a" or "none" or "null" or "-") return null;
        return double.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static string DescribeTable(Dictionary<string, object> report)
    {
        if (report.ContainsKey("error")) return (string)report["error"];
        var stats = (List<ColumnReport>)report["stats"]!;
        var lines = new List<string>
        {
            $"Table with {report["rows"]} rows × {report["columns"]} columns.",
        };
        lines.AddRange(stats.Select(s => s.Describe()));
        var correlations = (List<(string A, string B, double R)>)report["correlations"]!;
        if (correlations.Count > 0)
            lines.Add("Correlations: " + string.Join(", ",
                correlations.Select(c => $"{c.A}↔{c.B}: r={c.R:+0.00;-0.00}")));
        if (report["regression"] is Dictionary<string, object> reg && reg.Count > 0)
            lines.Add($"Regression: {reg["target"]} ≈ {Convert.ToDouble(reg["slope"]):0.###}×{reg["predictor"]} + {Convert.ToDouble(reg["intercept"]):0.###} (r²={Convert.ToDouble(reg["r_squared"]):0.00})");
        if (report["outliers"] is Dictionary<string, List<int>> outs && outs.Count > 0)
            lines.Add($"Outliers (|z|>{OutlierZ}): " + string.Join(", ",
                outs.Select(kv => $"{kv.Key}: rows {string.Join(",", kv.Value.Take(5))}")));
        return string.Join("\n", lines);
    }

    private static double TableConfidence(Dictionary<string, object> report) =>
        report.ContainsKey("error") ? 0.3 : Convert.ToInt32(report["rows"]) >= 4 ? 0.8 : 0.6;

    // ------------------------------------------------------------------ text
    /// <summary>Research-style summary: keywords + top sentences by word frequency.</summary>
    public static TextSummary SummarizeText(string text)
    {
        string clean = Regex.Replace(text.Trim(), @"\s+", " ");
        if (clean.Length == 0) return new TextSummary();
        var sentences = Regex.Split(clean, @"(?<=[.!?])\s+|\n+").Where(s => s.Trim().Length > 0).ToList();
        var words = Regex.Matches(clean.ToLowerInvariant(), "[a-z']+").Select(m => m.Value).ToList();
        var stop = new HashSet<string> { "the", "a", "an", "and", "or", "but", "of", "to", "in", "on", "for",
            "is", "are", "was", "were", "it", "this", "that", "with", "as", "at", "by", "be", "from",
            "has", "have", "had", "not", "no" };
        var freq = new Dictionary<string, int>();
        foreach (var w in words)
            if (!stop.Contains(w) && w.Length > 2) freq[w] = freq.GetValueOrDefault(w) + 1;
        var keywords = freq.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).Take(8).ToList();
        var scored = new List<(double Score, int Order, string Sentence)>();
        for (int i = 0; i < sentences.Count; i++)
        {
            var ws = Regex.Matches(sentences[i].ToLowerInvariant(), "[a-z']+").Select(m => m.Value).ToList();
            var hits = ws.Where(freq.ContainsKey).ToList();
            double score = hits.Count > 0 ? hits.Sum(w => freq[w]) / (double)hits.Count : 0;
            scored.Add((score, i, sentences[i].Trim()));
        }
        var chosen = scored.OrderByDescending(s => s.Score).ThenBy(s => s.Order)
            .Take(SummarySentences).OrderBy(s => s.Order).Select(s => s.Sentence).ToList();
        return new TextSummary
        {
            Summary = string.Join(" ", chosen),
            Keywords = keywords,
            Sentences = sentences.Count,
            Words = words.Count,
        };
    }

    /// <summary>Descriptive statistics for one column (serializable).</summary>
    public sealed class ColumnReport
    {
        /// <summary>Column name.</summary>
        public string Name { get; set; } = "";
        /// <summary>numeric | text | empty.</summary>
        public string Kind { get; set; } = "empty";
        /// <summary>Non-missing values.</summary>
        public int Count { get; set; }
        /// <summary>Missing cells.</summary>
        public int Missing { get; set; }
        /// <summary>Distinct values.</summary>
        public int Unique { get; set; }
        /// <summary>Mean (numeric columns).</summary>
        public double Mean { get; set; }
        /// <summary>Median.</summary>
        public double Median { get; set; }
        /// <summary>Sample standard deviation.</summary>
        public double Std { get; set; }
        /// <summary>Minimum.</summary>
        public double Minimum { get; set; }
        /// <summary>Maximum.</summary>
        public double Maximum { get; set; }
        /// <summary>Most frequent values (text columns).</summary>
        public List<(string Value, int Count)> TopValues { get; set; } = [];

        /// <summary>One-line description.</summary>
        public string Describe() => Kind switch
        {
            "numeric" => $"{Name}: n={Count}, mean={Mean:0.###}, median={Median:0.###}, std={Std:0.###}, range=[{Minimum:0.###}, {Maximum:0.###}]",
            "text" => $"{Name}: n={Count} (" + string.Join(", ", TopValues.Take(3).Select(kv => $"{kv.Item1}×{kv.Item2}")) + ")",
            _ => $"{Name}: empty",
        };
    }

    /// <summary>A document summary (keywords + chosen sentences).</summary>
    public sealed class TextSummary
    {
        /// <summary>The top sentences joined.</summary>
        public string Summary { get; set; } = "";
        /// <summary>Highest-frequency keywords.</summary>
        public List<string> Keywords { get; set; } = [];
        /// <summary>Sentence count.</summary>
        public int Sentences { get; set; }
        /// <summary>Word count.</summary>
        public int Words { get; set; }
    }
}
