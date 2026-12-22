using System.Text.RegularExpressions;
using Cognify.Reasoning;

namespace Cognify.Core;

/// <summary>
/// FEATURES 68/69 — analogy mapping and cause-effect chains, both read
/// strictly from taught knowledge so the mind never invents relations.
/// </summary>
public static class RelationalReasoning
{
    // FEATURE 68 — "A is to B as C is to ?"
    public static bool TryAnalogy(string text, KnowledgeBase kb, out string result, out double confidence)
    {
        result = "";
        confidence = 0.55;
        var m = Regex.Match(text,
            @"([a-z]+)\s+is\s+to\s+([a-z]+)\s+as\s+([a-z]+)\s+is\s+to\s*(?:\?|what)",
            RegexOptions.IgnoreCase);
        if (!m.Success) return false;
        var a = m.Groups[1].Value.ToLowerInvariant();
        var b = m.Groups[2].Value.ToLowerInvariant();
        var c = m.Groups[3].Value.ToLowerInvariant();

        // The relation that links A to B in the knowledge base — any
        // predicate counts (is, is-a, has, causes, ...).
        var link = kb.Query(a, null, null).FirstOrDefault(f => f.Object == b);
        if (link is null)
        {
            result = $"I can't map that analogy yet — I don't have a relation between {a} and {b}; " +
                     $"teach me both pairs and I'll try again.";
            return true;
        }
        // ...applied to C gives the answer.
        var hit = kb.Query(c, link.Predicate, null).FirstOrDefault();
        if (hit is null)
        {
            result = $"I know {a} {Rel(link.Predicate)} {b}, but I have nothing about {c} yet; " +
                     $"teach me and the analogy completes itself.";
            confidence = 0.6;
            return true;
        }
        result = $"{c} is to {hit.Object} — same relation: {a} {Rel(link.Predicate)} {b}, " +
                 $"so {c} {Rel(link.Predicate)} {hit.Object}.";
        confidence = 0.75;
        return true;
    }

    // FEATURE 69 — cause-effect chains ("what does X cause", "why X")
    public static bool TryCauseChain(string text, KnowledgeBase kb, out string result)
    {
        result = "";
        var flat = text.ToLowerInvariant().Trim();
        string? subject = null;
        var mWhat = Regex.Match(flat, @"what\s+does\s+([a-z]+)\s+cause");
        var mWhy = Regex.Match(flat, @"why\s+(?:does\s+)?([a-z]+)\s+(?:happen|occur)");
        if (mWhat.Success) subject = mWhat.Groups[1].Value;
        else if (mWhy.Success) subject = mWhy.Groups[1].Value;
        if (subject is null) return false;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var chain = new List<string> { subject };
        var current = subject;
        while (chain.Count < 4)
        {
            var next = kb.Query(current, "causes", null).FirstOrDefault();
            if (next is null || !seen.Add(next.Object)) break;
            chain.Add(next.Object);
            current = next.Object;
        }
        if (chain.Count < 2)
        {
            result = $"I don't know what {subject} causes yet — teach me with '{subject} causes ...'.";
            return true;
        }
        result = string.Join(", which causes ", chain) + ".";
        result = char.ToUpperInvariant(result[0]) + result.Substring(1);
        return true;
    }

    private static string Rel(string predicate) => predicate switch
    {
        "is-a" => "a", "has" => "has", _ => "causes",
    };

    private static readonly Regex Regex = new(
        @"([a-z]+)\s+is\s+to\s+([a-z]+)\s+as\s+([a-z]+)\s+is\s+to\s*(?:\?|what)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
}
