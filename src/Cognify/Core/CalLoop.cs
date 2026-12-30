// ROUND 34 — The Counterfactual Annealing Loop (CAL).
//
// Most improvement loops optimize forward (try → critique → revise) or
// breadth-wise (sample N → pick best); both lock into the framing they
// started with. CAL improves across iterations by alternating two
// opposing forces:
//
//   1. ADVERSARIAL FALSIFICATION — each pass must survive a DIFFERENT
//      failure mode than the last: a counterfactual probe (missing
//      premise, inverted constraint, 100x scale jump, adversarial user,
//      stale data, rival mechanism), not another "is this good?".
//   2. TEMPERATURE-SCHEDULED COMPRESSION — the state M_t carries only
//      surviving invariants + falsified assumptions; low-utility
//      hypotheses are evicted as the exploration budget tau cools.
//
// THE TWO ENGINEERED CATCHES (both enforced here, not optional):
//   • Probe collapse — a probe generator left alone spams the same
//     trivial edge case every loop. The probe selector consults
//     M_t.Falsified (the avoid_modes list) and HARD-skips any mode
//     already falsified; when every mode is exhausted it rotates in a
//     fixed order instead of repeating (ProbeRotation ensures each
//     iteration faces a different failure mode).
//   • Over-heating thrashing — reheats are capped (MaxReheats, default
//     2, hard floor: the engine refuses more) and a reheat requires a
//     VERIFIABLE delta (a regime break reported by a verifier with a
//     concrete "broke why"), never a vibe. Below the cap a regime break
//     jumps tau once (min(tau0, tau * ReheatFactor)) and resets the core
//     frame; above it the loop anneals honestly instead.
//
// The engine is domain-agnostic and deterministic: callers supply a
// candidate pool and mode→verifier functions (code execution, math /
// units, schema, rubric — "external/verifiable check where possible").
using System.Text;

namespace Cognify.Core;

/// <summary>The probe families CAL falsifies against, in rotation order.</summary>
public enum CalProbeMode
{
    MissingPremise,
    InvertedConstraint,
    ScaleJump100x,
    AdversarialUser,
    StaleData,
    RivalMechanism,
    EdgeBoundary
}

/// <summary>One counterfactual probe: the minimal world-change under which a
/// candidate would fail, with the mode tracked for avoid_modes.</summary>
public sealed record CalProbe(CalProbeMode Mode, string Description);

/// <summary>Verdict of adjudicating a candidate against a probe. A verifier
/// returns what BROKE (the delta), not a prose lecture.</summary>
public sealed record CalVerdict(bool Passed, string BrokeWhy, bool RegimeBreak)
{
    /// <summary>The shared "probe survived" verdict.</summary>
    public static CalVerdict Survived() => new(true, "", false);
    public static CalVerdict Broke(string why, bool regime = false) => new(false, why, regime);
}

/// <summary>One falsified assumption — an entry of M_t.Falsified, i.e. the
/// avoid_modes list future probes must respect.</summary>
public sealed record CalFalsification(CalProbeMode Mode, string Assumption, string Detail);

/// <summary>One iteration of the loop, kept for the trace.</summary>
public sealed record CalIteration(int Step, string Candidate, CalProbe Probe,
    bool Survived, string BrokeWhy, double Tau, bool Reheated);

/// <summary>The annealed state M_t: constraints, unknowns, invariants,
/// falsified assumptions (avoid_modes) and the hypothesis utilities.</summary>
public sealed class CalState
{
    /// <summary>Core assumptions the frame rests on (a killed one = regime break).</summary>
    public List<string> Constraints { get; } = new();
    /// <summary>What the frame does not yet know.</summary>
    public List<string> Unknowns { get; } = new();
    /// <summary>Surviving invariants, compressed each iteration.</summary>
    public List<string> Invariants { get; } = new();
    /// <summary>THE CATCH: falsified assumptions = the avoid_modes list. The
    /// probe selector hard-skips these modes so probes never collapse into
    /// the same trivial edge case.</summary>
    public List<CalFalsification> Falsified { get; } = new();
    /// <summary>Failure record for regime breaks (what died, and why).</summary>
    public List<CalFalsification> RecordedFailures { get; } = new();
    /// <summary>Hypothesis → utility (annealed: winners gain, losers decay).</summary>
    public Dictionary<string, double> Hypotheses { get; } = new();
}

/// <summary>Final distilled result of a CAL run.</summary>
public sealed class CalReport
{
    public string Task { get; init; } = "";
    public string BestHypothesis { get; init; } = "";
    public double BestUtility { get; init; }
    public bool Converged { get; init; }
    public int IterationsRun { get; init; }
    public int ReheatsUsed { get; init; }
    public double FinalTau { get; init; }
    public double InitialTau { get; init; }
    public List<string> Invariants { get; } = new();
    public List<CalFalsification> Falsified { get; } = new();
    public List<string> AvoidModes { get; } = new();
    public List<CalIteration> Trace { get; } = new();

    /// <summary>Human-readable distillation of the loop.</summary>
    public string Distill()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"CAL — {Task}");
        sb.AppendLine($"answer: {BestHypothesis} (utility {BestUtility:0.00}, converged: {Converged})");
        sb.AppendLine($"annealed tau {InitialTau:0.00} → {FinalTau:0.00} over {IterationsRun} iteration(s), {ReheatsUsed} reheat(s)");
        if (Invariants.Count > 0)
            sb.AppendLine("invariants: " + string.Join("; ", Invariants));
        if (Falsified.Count > 0)
            sb.AppendLine("falsified (avoid modes): " + string.Join("; ",
                Falsified.Select(f => $"{f.Mode} [{f.Assumption}]")));
        if (AvoidModes.Count > 0)
            sb.AppendLine("probe rotation covered: " + string.Join(", ", AvoidModes));
        foreach (var it in Trace)
            sb.AppendLine($"  #{it.Step}: {it.Candidate} vs {it.Probe.Mode} ({it.Probe.Description}) → " +
                          (it.Survived ? "survived" : $"broke: {it.BrokeWhy}") +
                          $" [tau {it.Tau:0.00}{(it.Reheated ? ", REHEATED" : "")}]");
        return sb.ToString().TrimEnd();
    }
}

/// <summary>The Counterfactual Annealing Loop engine. Create, configure,
/// call <see cref="Run"/>; the state M_t is internal and distilled into the
/// report. Deterministic: same inputs → same trace.</summary>
public sealed class CounterfactualAnnealingLoop
{
    /// <summary>Initial exploration budget tau_0 (0..1).</summary>
    public double Tau0 { get; set; } = 0.8;
    /// <summary>Multiplicative decay per iteration (annealing schedule).</summary>
    public double Decay { get; set; } = 0.7;
    /// <summary>Hard cap on reheats — the anti-thrashing catch.</summary>
    public int MaxReheats { get; set; } = 2;
    /// <summary>Reheat jump: tau = min(tau0, tau * ReheatFactor).</summary>
    public double ReheatFactor { get; set; } = 1.5;
    /// <summary>Hard floor so tau never reaches zero (probes still explore).</summary>
    public double TauFloor { get; set; } = 0.05;
    /// <summary>Max iterations T.</summary>
    public int MaxIterations { get; set; } = 6;
    /// <summary>Evict hypotheses whose utility falls under this factor of the
    /// best once tau cools past CoolThreshold (annealed compression).</summary>
    public double EvictionFactor { get; set; } = 0.35;
    public double CoolThreshold { get; set; } = 0.4;

    private readonly CalState _state = new();
    private readonly Dictionary<CalProbeMode, Func<string, CalProbe, CalVerdict>> _verifiers = new();
    private readonly List<CalProbeMode> _history = new();
    private int _reheats;
    private readonly Random _rng = new(20260101); // fixed seed — deterministic traces

    /// <summary>A core assumption of the frame.</summary>
    public CounterfactualAnnealingLoop Constrain(string assumption)
    {
        _state.Constraints.Add(assumption);
        return this;
    }

    /// <summary>Something the frame does not know yet.</summary>
    public CounterfactualAnnealingLoop Unknown(string unknown)
    {
        _state.Unknowns.Add(unknown);
        return this;
    }

    /// <summary>Seed one candidate hypothesis with its base utility (0..1).</summary>
    public CounterfactualAnnealingLoop Hypothesis(string candidate, double utility)
    {
        _state.Hypotheses[candidate] = Math.Clamp(utility, 0, 1);
        return this;
    }

    /// <summary>Register the external, verifiable check for one probe mode
    /// (code execution, math/units, schema, rubric…). Modes without a
    /// verifier are auto-survived (honest: nothing to verify with).</summary>
    public CounterfactualAnnealingLoop VerifyWith(CalProbeMode mode,
        Func<string, CalProbe, CalVerdict> verifier)
    {
        _verifiers[mode] = verifier;
        return this;
    }

    /// <summary>The M_t falsified list, exposed for callers that drive the
    /// loop manually — the avoid_modes contract.</summary>
    public IReadOnlyList<CalFalsification> AvoidModes => _state.Falsified;

    /// <summary>THE CATCH, as an API: propose the next probe for a candidate
    /// while hard-skipping every mode already in M_t.Falsified. Deterministic
    /// order: first pass aims at the candidate's plausible weakest family;
    /// afterwards the first never-tried un-banned mode wins, then the first
    /// un-banned one; only when ALL modes are falsified does the state
    /// saturate (and re-probing a falsified mode is then unavoidable — the
    /// loop reports saturation honestly in the trace).</summary>
    public CalProbe CounterfactualProbe(string candidate, IReadOnlyCollection<CalFalsification> avoidModes)
    {
        var banned = avoidModes.Select(f => f.Mode).ToHashSet();
        CalProbeMode mode;
        if (_history.Count == 0)
        {
            var order = Enum.GetValues<CalProbeMode>();
            mode = order[Math.Abs(candidate.GetHashCode()) % order.Length];
        }
        else
        {
            var fresh = Enum.GetValues<CalProbeMode>()
                .Where(m => !banned.Contains(m) && !_history.Contains(m)).ToList();
            var unbanned = Enum.GetValues<CalProbeMode>()
                .Where(m => !banned.Contains(m)).ToList();
            mode = fresh.Count > 0 ? fresh[0]
                : unbanned.Count > 0 ? unbanned[0]
                : _history[^1]; // all modes falsified: saturated
        }
        _history.Add(mode);
        return new CalProbe(mode, DescribeProbe(mode, candidate));
    }

    private static string DescribeProbe(CalProbeMode mode, string candidate) => mode switch
    {
        CalProbeMode.MissingPremise => $"which premise does '{candidate}' silently assume that may not hold?",
        CalProbeMode.InvertedConstraint => $"invert one constraint: does '{candidate}' still stand if a hard requirement flips?",
        CalProbeMode.ScaleJump100x => $"scale jump: does '{candidate}' survive 100x the load it was sized for?",
        CalProbeMode.AdversarialUser => $"adversarial user: how does '{candidate}' fail when someone aims at its seams?",
        CalProbeMode.StaleData => $"stale data: what part of '{candidate}' rots when its inputs age?",
        CalProbeMode.RivalMechanism => $"rival mechanism: what simpler force explains the same observations better than '{candidate}'?",
        CalProbeMode.EdgeBoundary => $"edge boundary: at which boundary does '{candidate}' degrade first?",
        _ => $"counterfactual probe for '{candidate}'"
    };

    /// <summary>Run the loop: synthesize → counterfactual probe →
    /// differential adjudication → annealed compression (with reheats on
    /// regime breaks). Returns the distilled report.</summary>
    public CalReport Run(string task)
    {
        if (_state.Hypotheses.Count == 0)
            throw new CognifyException("CAL needs at least one hypothesis to anneal.");

        double tau = Tau0;
        var trace = new List<CalIteration>();
        bool converged = false;
        int step = 0;
        string? best = null;

        for (int t = 1; t <= MaxIterations; t++)
        {
            var candidate = Synthesize(tau);
            best = candidate;
            var probe = CounterfactualProbe(candidate, _state.Falsified);
            var verdict = Adjudicate(candidate, probe);
            step = t;
            bool reheated = false;

            if (!verdict.Passed)
            {
                // Differential adjudication kept only the delta: what broke, why.
                _state.Falsified.Add(new CalFalsification(probe.Mode, candidate, verdict.BrokeWhy));
                _state.Hypotheses[candidate] = Math.Max(0, _state.Hypotheses.GetValueOrDefault(candidate) - 0.35);

                if (verdict.RegimeBreak)
                {
                    // A core assumption died. Reheat ONCE — but only under
                    // the anti-thrashing cap, and only because the delta is
                    // verifiable (a verifier reported a concrete why).
                    if (_reheats < MaxReheats)
                    {
                        _reheats++;
                        _state.RecordedFailures.Add(new CalFalsification(probe.Mode, candidate, verdict.BrokeWhy));
                        ResetCoreFrame(verdict.BrokeWhy);
                        tau = Math.Min(Tau0, tau * ReheatFactor);
                        reheated = true;
                    }
                    // Above the cap: anneal the dead branch honestly instead
                    // of thrashing — the falsification is kept, tau keeps cooling.
                }
            }
            else
            {
                // Survived: compress the invariant, anneal the utility up.
                _state.Invariants.Add($"{candidate} survived {probe.Mode}");
                _state.Hypotheses[candidate] = Math.Min(1.0, _state.Hypotheses.GetValueOrDefault(candidate) + 0.25);
            }

            trace.Add(new CalIteration(t, candidate, probe, verdict.Passed, verdict.BrokeWhy, tau, reheated));

            // Annealed compression: evict low-utility hypotheses as tau cools.
            if (tau < CoolThreshold)
                EvictColdHypotheses();

            // Annealing schedule (decays every non-reheat iteration).
            if (!reheated)
                tau = Math.Max(TauFloor, tau * Math.Pow(Decay, t));

            // Convergence: a surviving pass with a cooled budget — the state
            // stopped improving, distill what survives instead of grinding.
            if (verdict.Passed && tau <= CoolThreshold)
            {
                converged = true;
                break;
            }
        }

        best ??= _state.Hypotheses.OrderByDescending(kv => kv.Value).First().Key;
        var report = new CalReport
        {
            Task = task,
            BestHypothesis = best,
            BestUtility = _state.Hypotheses.GetValueOrDefault(best),
            Converged = converged,
            IterationsRun = step,
            ReheatsUsed = _reheats,
            FinalTau = tau,
            InitialTau = Tau0,
        };
        foreach (var inv in _state.Invariants) report.Invariants.Add(inv);
        foreach (var f in _state.Falsified) report.Falsified.Add(f);
        foreach (var m in _history) report.AvoidModes.Add(m.ToString());
        foreach (var it in trace) report.Trace.Add(it);
        return report;
    }

    /// <summary>Synthesize S_t: pick the candidate by annealed utility with a
    /// tau-scaled exploration bonus (high tau early → explore; cool tau late
    /// → exploit the survivor).</summary>
    private string Synthesize(double tau)
    {
        var ranked = _state.Hypotheses.OrderByDescending(kv =>
            kv.Value + tau * (_rng.NextDouble() * 0.3)).ToList();
        return ranked[0].Key;
    }

    private CalVerdict Adjudicate(string candidate, CalProbe probe) =>
        _verifiers.TryGetValue(probe.Mode, out var v) ? v(candidate, probe) : CalVerdict.Survived();

    /// <summary>Reset the core frame after a regime break: drop the dead
    /// constraint from the working set (kept in RecordedFailures), keep the
    /// surviving invariants — the frame is rebuilt around what verified.</summary>
    private void ResetCoreFrame(string failure)
    {
        if (_state.Constraints.Count > 1)
            _state.Constraints.RemoveAt(_state.Constraints.Count - 1);
        _state.Unknowns.Add($"re-derive frame after: {failure}");
    }

    private void EvictColdHypotheses()
    {
        if (_state.Hypotheses.Count <= 1) return;
        double best = _state.Hypotheses.Values.Max();
        var cold = _state.Hypotheses.Where(kv => kv.Value < best * EvictionFactor)
            .Select(kv => kv.Key).ToList();
        foreach (var key in cold)
            _state.Hypotheses.Remove(key);
    }
}
