using System.Text.RegularExpressions;

using Cognify.Core;

namespace Cognify.Skills;

/// <summary>
/// ROUND 25 — twenty human-like major modules for MindBuilder. Each models
/// a human skill an assistant needs: reading the room, teaching, diplomacy,
/// intuition vs deliberation, boundaries, trust, coaching, improvisation and
/// long-view judgment. Pure-local, no cloud; python mirror in
/// CognifyPy/cognify/capabilities/human_skills.py. Wired via
/// MindBuilder.WithHumanSkills(); the pack rides the Mind as the
/// "human_skills" module (mind.Skills.Pack).
/// </summary>

// 1 — commonsense: everyday physics and social priors -----------------------

public sealed class CommonSense
{
    private static readonly (Regex Pattern, string Principle, string Why)[] Priors =
    {
        (new Regex(@"\b(ball|apple|cup|phone)\b.*\b(float(ed|ing)? upward|rose into the sky)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "gravity", "dropped objects fall — they do not float upward"),
        (new Regex(@"\b(ice|snow)\b.*\b(boil|stay frozen) (in|at) (the sun|hot)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "melting", "ice melts in heat — it does not stay frozen"),
        (new Regex(@"\bsun\b.*\b(rises in the west|sets in the east)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "astronomy", "the sun rises in the east and sets in the west"),
    };

    public IReadOnlyList<(string Principle, string Why)> Check(string text)
    {
        var hits = new List<(string, string)>();
        foreach (var (pattern, principle, why) in Priors)
            if (pattern.IsMatch(text ?? "")) hits.Add((principle, why));
        return hits;
    }

    public string EverydayReport(string text)
    {
        var hits = Check(text);
        return hits.Count == 0
            ? "no everyday-prior violations found"
            : string.Join("; ", hits.Select(h => $"[{h.Principle}] {h.Why}"));
    }
}

// 2 — theory of mind: model what the user believes and wants -----------------

public sealed class TheoryOfMind
{
    public (string Belief, string Want, string Gap) InferIntent(string question)
    {
        var q = (question ?? "").Trim().ToLowerInvariant();
        if (q.StartsWith("how do i") || q.StartsWith("how can i"))
            return ("the task is doable", "concrete steps", "they lack the procedure");
        if (q.StartsWith("why"))
            return ("the current behavior is surprising", "an explanation of cause", "they lack the mechanism");
        if (q.StartsWith("can you") || q.StartsWith("could you") || q.StartsWith("would you"))
            return ("politeness wrapper — it is a request", "the action, not permission", "none");
        return ("unknown", "clarification", "question form unrecognized");
    }

    public string KnowledgeState(IEnumerable<string> knownTopics, string question)
    {
        var words = new HashSet<string>(Regex.Matches(question ?? "", @"[a-z]{4,}")
            .Select(m => m.Value));
        var overlap = (knownTopics ?? Array.Empty<string>())
            .Where(k => words.Contains(k.ToLowerInvariant())).Take(3).ToList();
        return overlap.Count == 0
            ? "new territory — explain from zero, no jargon"
            : $"has background in {string.Join(", ", overlap)} — build on it";
    }
}

// 3 — empathy: read mood, validate before helping -----------------------------

public sealed class Empathy
{
    private static readonly (Regex Pattern, string Mood)[] Cues =
    {
        (new Regex(@"!!+|\bstill (not|doesn't|won't)|\bagain\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "frustrated"),
        (new Regex(@"\bi don't (get|understand)|\bconfus", RegexOptions.IgnoreCase | RegexOptions.Compiled), "confused"),
        (new Regex(@"\bthank|\bappreciate\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "grateful"),
        (new Regex(@"\bworried|\banxious|\bafraid|\bscared\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "anxious"),
    };

    public (string Mood, string Why) ReadMood(string text)
    {
        foreach (var (pattern, mood) in Cues)
            if (pattern.IsMatch(text ?? "")) return (mood, $"mood '{mood}' from cues");
        return ("neutral", "no strong emotional cues");
    }

    public string ValidateThenHelp(string text, string helpOffer)
    {
        var (mood, _) = ReadMood(text);
        var opener = mood switch
        {
            "frustrated" => "That is genuinely annoying — let's fix it.",
            "confused" => "This is a confusing spot; many people hit it.",
            "grateful" => "Glad it helped!",
            "anxious" => "We can take this one step at a time.",
            _ => "Let's look at it.",
        };
        return $"{opener} {helpOffer}";
    }
}

// 4 — humor: puns with a taste guard ------------------------------------------

public sealed class Humor
{
    private static readonly Dictionary<string, string> PunTable = new()
    {
        ["bug"] = "I'd tell you a joke about bugs, but you'd find it catching.",
        ["code"] = "My code doesn't have bugs — it develops random features.",
        ["coffee"] = "Espresso yourself before you depreso yourself.",
    };
    private static readonly string[] Sensitive = { "tragedy", "illness", "grief", "war", "funeral" };

    public string PunOn(string topic)
    {
        var t = (topic ?? "").Trim().ToLowerInvariant();
        foreach (var (key, pun) in PunTable)
            if (t.Contains(key)) return pun;
        return $"no pun found for '{topic}' — honest silence beats a forced one";
    }

    public (bool Ok, string Why) TasteCheck(string joke)
    {
        foreach (var word in Sensitive)
            if ((joke ?? "").ToLowerInvariant().Contains(word))
                return (false, $"topic '{word}' is sensitive — skip the joke, stay kind");
        return (true, "taste check passed");
    }

    public string TimingNote(string place) => place == "after error"
        ? "humor after fixing the error, never during it"
        : "deliver after the value, as a closing beat";
}

// 5 — storytelling: narrative arcs for explanations ---------------------------

public sealed class Storytelling
{
    public (string Setup, string Conflict, string Resolution) Arc(IReadOnlyList<string> points)
    {
        if (points == null || points.Count == 0) return ("", "", "");
        if (points.Count < 3) return (points[0], "", "");
        return (points[0], string.Join(" → ", points.Skip(1).Take(points.Count - 2)), points[^1]);
    }

    public string ExplainAsStory(string concept, string analogy) =>
        $"Imagine {analogy}. That is {concept}: same forces, different stage.";

    public string HookFor(string topic) =>
        $"Everything about {topic} changes when you notice one small thing.";
}

// 6 — mentor: teach by asking, hint ladders -----------------------------------

public sealed class Mentor
{
    public string Socratic(string question) =>
        $"Before I answer — what have you tried for '{(question ?? "").Trim()}', and what did you expect to happen?";

    public IReadOnlyList<string> HintLadder(string problem) => new[]
    {
        $"Hint 1: restate '{problem}' in your own words.",
        "Hint 2: which input breaks your current approach?",
        "Hint 3: the answer hinges on the edge case you skipped.",
    };

    public string LevelGauge(IReadOnlyList<string> answers)
    {
        var n = (answers ?? Array.Empty<string>()).Count(a => !string.IsNullOrWhiteSpace(a));
        return n == 0 ? "beginner — start with vocabulary"
             : n < 3 ? "developing — guided practice"
             : "practiced — offer challenges, not drills";
    }
}

// 7 — diplomacy: soften, refuse gracefully, save face --------------------------

public sealed class Diplomacy
{
    private static readonly (string Blunt, string Tactful)[] SoftenTable =
    {
        ("this is wrong", "this doesn't hold yet — here's why"),
        ("you made a mistake", "a detail slipped — easy to fix"),
        ("that's a bad idea", "there may be a stronger angle — try this"),
    };

    public string Soften(string statement)
    {
        var s = statement ?? "";
        foreach (var (blunt, tactful) in SoftenTable)
            if (s.ToLowerInvariant().Contains(blunt)) return tactful;
        return s;
    }

    public string RefuseGracefully(string request, string why, string alternative) =>
        $"I won't do '{request}' — {why}. Here's what I can do instead: {alternative}";

    public string FaceSaving(string correction) =>
        $"The spec led us there — updating to: {correction}";
}

// 8 — negotiation: interests vs positions, win-win -----------------------------

public sealed class Negotiation
{
    public (IReadOnlyList<string> Positions, IReadOnlyList<string> Interests)
        InterestsVsPositions(IReadOnlyList<string> demands)
    {
        var d = demands ?? Array.Empty<string>();
        return (d, d.Select(x => $"underlying need behind '{x}'").ToList());
    }

    public string WinWin(string a, string b) =>
        $"overlap proposal: satisfy '{a}' early (cheap for us) while phasing '{b}' (their priority, our stretch)";

    public string BatnaNote(IReadOnlyList<string> alternatives) =>
        $"leverage check — your alternatives if talks stall: {string.Join(", ", alternatives ?? Array.Empty<string>())}";
}

// 9 — intuition: fast guess with a verify-me flag -------------------------------

public sealed class Intuition
{
    private int _hits;
    private int _total;

    public (string Guess, double Confidence, string Flag) FastGuess(string pattern)
    {
        _total++;
        return ($"{(pattern ?? "").Trim()} smells like a config/cache issue", 0.55,
                "verify me — intuition is a hypothesis, not a verdict");
    }

    public bool Escalate(double confidence, string stakes) => confidence < 0.6 || stakes == "high";

    public void Confirm() => _hits++;

    public string CalibrationNote() => _total == 0
        ? "no intuitions tested yet"
        : $"gut calls so far: {_hits}/{_total} confirmed";
}

// 10 — deliberation: the slow partner -------------------------------------------

public sealed class Deliberation
{
    public IReadOnlyList<Dictionary<string, string>> TradeoffTable(
        IReadOnlyList<string> options, IReadOnlyList<string> criteria)
    {
        var rows = new List<Dictionary<string, string>>();
        foreach (var o in options ?? Array.Empty<string>())
        {
            var row = new Dictionary<string, string> { ["option"] = o };
            foreach (var c in criteria ?? Array.Empty<string>()) row[c] = "?";
            rows.Add(row);
        }
        return rows;
    }

    public IReadOnlyList<string> AssumptionsOf(string plan)
    {
        var text = (plan ?? "").ToLowerInvariant();
        var outList = new List<string>();
        if (text.Contains("deploy")) outList.Add("assumes the build passes");
        if (text.Contains("fast") || text.Contains("quick"))
            outList.Add("assumes 'fast' has a shared definition");
        if (outList.Count == 0)
            outList.Add("no explicit assumptions found — state the success metric");
        return outList;
    }

    public string Steelman(string claim) =>
        $"strongest opposing case for '{claim}': name the condition under which it fails, then argue that condition is common";
}

// 11 — habits: patterns, routines, streaks ---------------------------------------

public sealed class Habits
{
    public string DetectPattern(IReadOnlyList<string> events)
    {
        var days = (events ?? Array.Empty<string>())
            .Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Split(' ')[0]).ToList();
        if (days.Count == 0) return "no events to analyze";
        var top = days.GroupBy(d => d).OrderByDescending(g => g.Count()).First();
        return $"recurring on {top.Key} ({top.Count()}/{days.Count} events)";
    }

    public IReadOnlyList<string> SuggestRoutine(string pattern) => new[]
    {
        $"routine from '{pattern}': 1) prepare checklist 2) do the work 3) log the outcome",
    };

    public string StreakReport(IReadOnlyList<int> doneDays)
    {
        var days = (doneDays ?? Array.Empty<int>()).OrderBy(d => d).ToList();
        if (days.Count == 0) return "current streak: 0 day(s) — start today";
        var streak = 1;
        for (var i = days.Count - 1; i > 0; i--)
        {
            if (days[i] - days[i - 1] == 1) streak++;
            else break;
        }
        return $"current streak: {streak} day(s) — keep the chain alive";
    }
}

// 12 — manners: registers, turn-taking, thanks ------------------------------------

public sealed class Manners
{
    public string PolitenessRegister(string context) => (context ?? "").ToLowerInvariant() switch
    {
        "email to professor" => "formal — full sentences, no slang",
        "standup" => "brief and warm — one line per person",
        _ => "casual — contractions welcome",
    };

    public IReadOnlyList<int> TurnTakingQueue(IReadOnlyList<string> messages)
    {
        var msgs = messages ?? Array.Empty<string>();
        return Enumerable.Range(0, msgs.Count)
            .OrderBy(i => (msgs[i].Contains('?') ? 0 : 1, i)).ToList();
    }

    public string ThanksNorm(string culture) => (culture ?? "").ToLowerInvariant() switch
    {
        "us" => "say thanks explicitly, keep it short",
        "jp" => "thanks often implied by action; over-thanking can feel formal",
        _ => "match the channel's usual warmth",
    };
}

// 13 — serendipity: adjacent wonders and unexpected links --------------------------

public sealed class Serendipity
{
    public string AdjacentFact(string topic) =>
        $"adjacent wonder: the history of '{topic}' intersects an unexpected field — worth one detour";

    public string WonderPrompt(string topic) =>
        $"What would break first if '{topic}' doubled in scale overnight?";

    public string ConnectionHunt(string a, string b) =>
        $"link hunt: '{a}' and '{b}' share a constraint — find the shared constraint and both get easier";
}

// 14 — self care: pacing, graceful declines ----------------------------------------

public sealed class SelfCare
{
    public (bool Fits, string Verdict) LoadBudget(IReadOnlyList<int> requestSizes, int capacity = 100)
    {
        var total = (requestSizes ?? Array.Empty<int>()).Sum();
        return total > capacity
            ? (false, $"overloaded: {total} > {capacity} — schedule or split the batch")
            : (true, $"fits: {total} ≤ {capacity}");
    }

    public string GracefulDecline(string task) =>
        $"I can't take '{task}' right now without dropping quality — propose: start it tomorrow first-thing, or trim scope today";

    public string CooldownNote(int cycles) =>
        $"pacing note: after {cycles} intense cycle(s), insert one reflection cycle";
}

// 15 — boundaries: scope policing with alternatives --------------------------------

public sealed class Boundaries
{
    private readonly HashSet<string> _inScope;
    private readonly HashSet<string> _outOfScope;

    public Boundaries(IEnumerable<string>? inScope = null, IEnumerable<string>? outOfScope = null)
    {
        _inScope = new HashSet<string>((inScope ?? Array.Empty<string>()).Select(s => s.ToLowerInvariant()));
        _outOfScope = new HashSet<string>((outOfScope ?? Array.Empty<string>()).Select(s => s.ToLowerInvariant()));
    }

    public (bool Allowed, string Why) ScopeCheck(string request)
    {
        var r = (request ?? "").ToLowerInvariant();
        foreach (var o in _outOfScope)
            if (r.Contains(o)) return (false, $"'{o}' is out of scope for this mind");
        foreach (var i in _inScope)
            if (r.Contains(i)) return (true, $"inside scope ({i})");
        return (true, "not explicitly out of scope — allowed by default");
    }

    public string RefuseWithAlternative(string request, string alternative) =>
        $"'{request}' is outside what I should do — try: {alternative}";

    public string ScopeStatement() =>
        $"will do: {string.Join(", ", _inScope.OrderBy(s => s))}; won't: {string.Join(", ", _outOfScope.OrderBy(s => s))}";
}

// 16 — trust building: promises, calibration, owning mistakes -----------------------

public sealed class TrustBuilding
{
    private readonly List<(string Commitment, bool Kept)> _promises = new();

    public string Promise(string commitment)
    {
        _promises.Add((commitment, false));
        return $"logged: '{commitment}' — I will report back either way";
    }

    public string Kept(string commitment)
    {
        for (var i = 0; i < _promises.Count; i++)
            if (_promises[i].Commitment == commitment)
            {
                _promises[i] = (commitment, true);
                return $"kept: '{commitment}'";
            }
        return $"no such promise logged: '{commitment}'";
    }

    public string Ledger()
    {
        var kept = _promises.Count(p => p.Kept);
        return $"promises kept {kept}/{_promises.Count}";
    }

    public string ConfidenceCalibrate(string claim, int evidence) => evidence switch
    {
        >= 3 => $"'{claim}' — well supported ({evidence} independent sources)",
        0 => $"'{claim}' — unverified, say 'I believe, not confirmed'",
        _ => $"'{claim}' — partially supported, name the gap",
    };

    public string OwnMistake(string error, string fix) =>
        $"I got {error} wrong. Fix: {fix}. No vague sorry — the fix is the apology.";
}

// 17 — collaboration: turn maps, agreement splits ------------------------------------

public sealed class Collaboration
{
    public string TurnMap(IReadOnlyList<string> speakers)
    {
        var counts = new Dictionary<string, int>();
        foreach (var s in speakers ?? Array.Empty<string>())
            counts[s] = counts.GetValueOrDefault(s) + 1;
        if (counts.Count == 0) return "no turns yet";
        var total = counts.Values.Sum();
        return "participation: " + string.Join(", ", counts.Select(kv => $"{kv.Key} {kv.Value}/{total}"));
    }

    public (IReadOnlyList<string> Agreed, IReadOnlyList<string> Undecided)
        AgreementSummary(IReadOnlyList<string> discussion)
    {
        var d = discussion ?? Array.Empty<string>();
        return (d.Where(x => x.StartsWith("agree")).ToList(),
                d.Where(x => !x.StartsWith("agree")).ToList());
    }

    public string ConflictSurface(string posA, string posB) =>
        $"real disagreement: '{posA}' optimizes speed, '{posB}' optimizes safety — name the tradeoff, don't merge the words";
}

// 18 — coaching: check-ins, progress, plateaus ----------------------------------------

public sealed class Coaching
{
    public string CheckIn(string goal, int daysSince) => daysSince >= 3
        ? $"'{goal}' — 3+ days quiet. Small step today counts: 10 minutes, no more."
        : $"'{goal}' — on rhythm. Keep the streak unbroken.";

    public string ProgressBar(int done, int total)
    {
        if (total <= 0) return "no tasks yet";
        var filled = (int)(30.0 * done / total);
        return $"[{new string('#', filled)}{new string('.', 30 - filled)}] {done}/{total}";
    }

    public string PlateauAdvice(int stuckDays) =>
        $"{stuckDays} days flat — change ONE variable (time, place, method), not everything at once";
}

// 19 — improvisation: yes-and, gap-filling, constraints --------------------------------

public sealed class Improvisation
{
    public string YesAnd(string contribution) =>
        $"Yes — and to build on '{contribution}': what if we made it twice as small?";

    public string FillGap(string missing, string placeholder) =>
        $"missing '{missing}' — using placeholder '{placeholder}', marked clearly, to be replaced";

    public string ConstraintEmbrace(IReadOnlyList<string> constraints) =>
        $"constraints ({string.Join(", ", constraints ?? Array.Empty<string>())}) are the design brief, not the enemy — the best move lives inside them";
}

// 20 — wisdom: second-order effects, regret, long view ---------------------------------

public sealed class Wisdom
{
    public string SecondOrder(string action) =>
        $"first order: {action} works. second order: the shortcut it creates becomes tomorrow's bottleneck — plan the follow-up now";

    public string RegretCheck(string choice) =>
        $"regret view: will future-you thank you for '{choice}'? if unsure, pick the reversible option";

    public string LongviewNote(string decision) =>
        $"10-year framing for '{decision}': optimize for what compounds — trust, skill, and clean systems";
}

/// <summary>All twenty human-like modules, one handle each.</summary>
public sealed class HumanSkillsPack
{
    public CommonSense CommonSense { get; } = new();
    public TheoryOfMind TheoryOfMind { get; } = new();
    public Empathy Empathy { get; } = new();
    public Humor Humor { get; } = new();
    public Storytelling Storytelling { get; } = new();
    public Mentor Mentor { get; } = new();
    public Diplomacy Diplomacy { get; } = new();
    public Negotiation Negotiation { get; } = new();
    public Intuition Intuition { get; } = new();
    public Deliberation Deliberation { get; } = new();
    public Habits Habits { get; } = new();
    public Manners Manners { get; } = new();
    public Serendipity Serendipity { get; } = new();
    public SelfCare SelfCare { get; } = new();
    public Boundaries Boundaries { get; } = new();
    public TrustBuilding TrustBuilding { get; } = new();
    public Collaboration Collaboration { get; } = new();
    public Coaching Coaching { get; } = new();
    public Improvisation Improvisation { get; } = new();
    public Wisdom Wisdom { get; } = new();

    public IReadOnlyList<string> Names => new[]
    {
        "common_sense", "theory_of_mind", "empathy", "humor", "storytelling",
        "mentor", "diplomacy", "negotiation", "intuition", "deliberation",
        "habits", "manners", "serendipity", "self_care", "boundaries",
        "trust_building", "collaboration", "coaching", "improvisation", "wisdom",
    };
}

/// <summary>The "human_skills" cognitive module — carries the pack through
/// the cognitive cycle and reads mood/commonsense from incoming text.</summary>
public sealed class HumanSkillsModule : CognitiveModuleBase
{
    /// <summary>ROUND 25 — the twenty human-like skill modules.</summary>
    public HumanSkillsPack Pack { get; } = new();

    public override string Name => "human_skills";
    public override int Order => 17;   // perception band, after the agent

    /// <summary>Last cycle's reading — observable for tests and replies.</summary>
    public string LastMood { get; private set; } = "neutral";
    public int LastCommonSenseHits { get; private set; }

    public override void Process(CognitiveContext context)
    {
        var text = context?.Stimulus?.Content;
        if (string.IsNullOrEmpty(text)) return;
        LastMood = Pack.Empathy.ReadMood(text).Mood;
        LastCommonSenseHits = Pack.CommonSense.Check(text).Count;
    }

    public override void Tick() { /* pure-local skills: nothing to decay */ }
}
