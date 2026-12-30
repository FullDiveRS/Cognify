using Cognify.Reasoning;

namespace Cognify.Core;

/// <summary>
/// FEATURES 91/92 — quiz mode with spaced-repetition bookkeeping: "quiz me"
/// picks the taught fact asked least recently (weakest first), asks it as
/// a question, and checks the user's next answer.
/// </summary>
public sealed class QuizBook
{
    private readonly Dictionary<string, (DateTime LastAsked, int Correct)> _log = new();
    private (string Subject, string Answer)? _pending;
    private int _asked;

    public bool HasPending => _pending is not null;

    /// <summary>Quiz tally for progress reports (FEATURE 94).</summary>
    public (int Asked, int Correct) Score =>
        (_asked, _log.Values.Sum(e => e.Correct));

    /// <summary>True when the input asks to be quizzed.</summary>
    public static bool IsQuizRequest(string text)
    {
        var flat = text.ToLowerInvariant().Trim();
        return flat.Contains("quiz me") || flat.Contains("test me");
    }

    /// <summary>Picks a question about the least-recently-asked taught fact.</summary>
    public (string Question, string Answer)? NextQuestion(KnowledgeBase kb)
    {
        var facts = kb.AllFacts()
            .Where(f => f.Predicate is "is" or "is-a" or "has")
            .OrderBy(f => _log.TryGetValue(f.Subject, out var e) ? e.LastAsked.Ticks : 0)
            .ToList();
        if (facts.Count == 0) return null;
        _asked++;
        var fact = facts[0];
        _log[fact.Subject] = (DateTime.UtcNow,
            _log.TryGetValue(fact.Subject, out var e2) ? e2.Correct : 0);
        _pending = (fact.Subject, fact.Object);
        return ($"Quick quiz: what is {fact.Subject}?", fact.Object);
    }

    /// <summary>Checks the user's answer to a pending quiz question.</summary>
    public (bool Correct, string Answer)? CheckAnswer(string text)
    {
        if (_pending is not (var subject, var answer)) return null;
        _pending = null;
        var correct = !string.IsNullOrWhiteSpace(text) &&
                      text.Contains(answer, StringComparison.OrdinalIgnoreCase);
        if (correct && _log.ContainsKey(subject))
            _log[subject] = (_log[subject].LastAsked, _log[subject].Correct + 1);
        return (correct, answer);
    }
}
