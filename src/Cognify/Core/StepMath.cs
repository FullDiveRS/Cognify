using System.Globalization;
using System.Text.RegularExpressions;

namespace Cognify.Core;

/// <summary>
/// FEATURE 73 — arithmetic step display: two-operation expressions are
/// evaluated left-to-right with each step shown, so the working is part
/// of the answer ("12 * 15 + 3" → Step 1: 12 × 15 = 180; Step 2: 180 + 3 = 183).
/// </summary>
public static class StepMath
{
    private static readonly Regex TwoOp = new(
        @"(\d+(?:\.\d+)?)\s*([+*x/-])\s*(\d+(?:\.\d+)?)\s*([+*x/-])\s*(\d+(?:\.\d+)?)",
        RegexOptions.IgnoreCase);

    public static bool HasTwoOps(string text) => TwoOp.IsMatch(text);

    /// <summary>
    /// Solves left-to-right. Returns false when the expression isn't a
    /// two-op arithmetic chain. Division by zero stops with an honest line.
    /// </summary>
    public static bool TrySteps(string text, bool verbose, out string result)
    {
        result = "";
        var m = TwoOp.Match(text);
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var a)) return false;
        if (!double.TryParse(m.Groups[3].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var b)) return false;
        if (!double.TryParse(m.Groups[5].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var c)) return false;
        var op1 = m.Groups[2].Value;
        var op2 = m.Groups[4].Value;
        if (!Apply(a, op1, b, out var mid, out var sym1)) { result = "Division by zero is undefined."; return true; }
        if (!Apply(mid, op2, c, out var final, out var sym2)) { result = "Division by zero is undefined."; return true; }
        if (verbose)
        {
            result = $"Step 1: {m.Groups[1].Value} {sym1} {m.Groups[3].Value} = {Fmt(mid)}; " +
                     $"Step 2: {Fmt(mid)} {sym2} {m.Groups[5].Value} = {Fmt(final)}.";
        }
        else
        {
            result = $"{m.Groups[1].Value} {sym1} {m.Groups[3].Value} {sym2} {m.Groups[5].Value} = {Fmt(final)}.";
        }
        return true;
    }

    private static bool Apply(double a, string op, double b, out double val, out string sym)
    {
        val = 0;
        sym = op switch { "*" or "x" => "×", "/" => "/", _ => op };
        switch (op)
        {
            case "+": val = a + b; return true;
            case "-": val = a - b; return true;
            case "*" or "x": val = a * b; return true;
            case "/":
                if (b == 0) return false;
                val = a / b; return true;
            default: return false;
        }
    }

    private static string Fmt(double v) =>
        v == Math.Floor(v)
            ? ((long)v).ToString(CultureInfo.InvariantCulture)
            : Math.Round(v, 4).ToString(CultureInfo.InvariantCulture);
}
