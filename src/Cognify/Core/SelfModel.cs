namespace Cognify.Core;

/// <summary>
/// FEATURE 41 — the self-model: a capability registry the mind can answer
/// from honestly. Skills carry a proficiency and an evidence count; asking
/// "can you …?" matches the request against the registry and answers with
/// PROOF of a known skill, or plainly says "not yet" and names what the
/// mind CAN do. No bluffing: an unregistered skill is admitted as missing.
/// </summary>
public sealed class SelfModel
{
    /// <summary>One capability the mind believes it has (or lacks).</summary>
    public sealed record Skill(string Name, string[] Keywords, double Proficiency, int Evidence);

    private readonly object _gate = new();
    private readonly List<Skill> _skills = [];

    /// <summary>Registered skills, best first.</summary>
    public IReadOnlyList<Skill> Skills
    {
        get { lock (_gate) return _skills.OrderByDescending(s => s.Proficiency).ToList(); }
    }

    /// <summary>Registers (or refreshes) a skill.</summary>
    public void Register(string name, string[] keywords, double proficiency = 0.6, int evidence = 0)
    {
        lock (_gate)
        {
            _skills.RemoveAll(s => s.Name == name);
            _skills.Add(new Skill(name, keywords, Math.Clamp(proficiency, 0, 1), evidence));
        }
    }

    /// <summary>Records one use of a skill: exponential moving average on
    /// its proficiency and +1 evidence. Unknown names are ignored.</summary>
    public void NoteUse(string name, bool success)
    {
        lock (_gate)
        {
            int i = _skills.FindIndex(s => s.Name == name);
            if (i < 0) return;
            var s = _skills[i];
            double p = s.Proficiency + (success ? 0.1 : -0.1) * (1 - s.Proficiency);
            _skills[i] = s with { Proficiency = Math.Clamp(p, 0.05, 0.99), Evidence = s.Evidence + 1 };
        }
    }

    /// <summary>
    /// Answers a "can you …" request from the registry. Returns null when
    /// the stimulus is not a capability question (caller falls through to
    /// the normal paths — trained dialogue still wins).
    /// </summary>
    public string? TryAnswerCanYou(string stimulus)
    {
        var text = stimulus.Trim().ToLowerInvariant();
        if (!(text.StartsWith("can you") || text.StartsWith("could you") || text.StartsWith("do you know how to")))
            return null;
        var request = text.Replace("can you", "").Replace("could you", "")
            .Replace("do you know how to", "").Trim(' ', '?', '.');

        Skill? best = null; int bestOverlap = 0;
        lock (_gate)
        {
            foreach (var s in _skills)
            {
                int overlap = s.Keywords.Count(k => request.Contains(k, StringComparison.Ordinal));
                if (overlap > bestOverlap) { best = s; bestOverlap = overlap; }
            }
        }

        if (best is null || bestOverlap == 0)
        {
            var names = Skills.Take(3).Select(s => s.Name).ToList();
            return names.Count > 0
                ? $"not yet — I cannot {request}. What I can do: {string.Join(", ", names)}."
                : $"not yet — I cannot {request}; nothing is registered yet.";
        }
        return best.Proficiency >= 0.5
            ? $"yes — {best.Name} (skill {best.Proficiency:0.00}, {best.Evidence} uses). {request}: that is within my range."
            : $"partly — {best.Name} is still new to me (skill {best.Proficiency:0.00}), so I would try {request} carefully.";
    }
}
