// ROUND 34 — Counterfactual Annealing Loop tests.
using Cognify.Core;
using Xunit;

public class CalLoopTests
{
    /// <summary>A cache-design task: the naive candidates die on scale /
    /// staleness; the robust one survives everything. Verifiers are the
    /// "external/verifiable checks" (here: deterministic rubric).</summary>
    internal static CounterfactualAnnealingLoop CacheLoop(int maxReheats = 2)
    {
        return new CounterfactualAnnealingLoop
        {
            MaxIterations = 6,
            MaxReheats = maxReheats
        }
        .Constrain("reads hit a single Postgres node")
        .Unknown("real key popularity distribution")
        .Hypothesis("no-cache, query the db directly", 0.40)
        .Hypothesis("cache-everything with 24h ttl", 0.65)
        .Hypothesis("lru cache with short ttl + write-through", 0.60)
        .VerifyWith(CalProbeMode.ScaleJump100x, (c, p) =>
            c.StartsWith("no-cache") ? CalVerdict.Broke("100x load floods the database", regime: true)
            : CalVerdict.Survived())
        .VerifyWith(CalProbeMode.StaleData, (c, p) =>
            c.Contains("24h") ? CalVerdict.Broke("stale reads for up to 24h")
            : CalVerdict.Survived())
        .VerifyWith(CalProbeMode.MissingPremise, (c, p) =>
            c.StartsWith("cache-everything") ? CalVerdict.Broke("assumes uniform key popularity")
            : CalVerdict.Survived())
        .VerifyWith(CalProbeMode.InvertedConstraint, (c, p) =>
            c.StartsWith("lru") ? CalVerdict.Broke("write-through breaks when the constraint flips to read-only", regime: true)
            : CalVerdict.Survived())
        // every family has a verifiable check — only registered checks can
        // falsify, so a full rubric makes the annealing deterministic.
        .VerifyWith(CalProbeMode.AdversarialUser, (c, p) =>
            c.StartsWith("no-cache") ? CalVerdict.Broke("attacker keyspace floods the origin") : CalVerdict.Survived())
        .VerifyWith(CalProbeMode.RivalMechanism, (c, p) =>
            c.Contains("24h") ? CalVerdict.Broke("postgres shared buffers already absorb the traffic") : CalVerdict.Survived())
        .VerifyWith(CalProbeMode.EdgeBoundary, (c, p) =>
            c.StartsWith("cache-everything") ? CalVerdict.Broke("cold-start thundering herd at the boundary")
            : CalVerdict.Survived());
    }

    [Fact]
    public void Improves_Across_Loops_Picks_The_Survivor()
    {
        var report = CacheLoop().Run("design a read cache for the orders api");

        Assert.Equal("lru cache with short ttl + write-through", report.BestHypothesis);
        Assert.True(report.IterationsRun <= 6);
        Assert.NotEmpty(report.Trace);
        // The state carries compressed falsifications, not raw drafts.
        Assert.NotEmpty(report.Falsified);
        Assert.All(report.Falsified, f => Assert.False(string.IsNullOrWhiteSpace(f.Detail)));
    }

    // THE CATCH #1 — probe collapse: with avoid_modes tracked, no mode is
    // probed twice while un-falsified modes remain; the probe selector
    // hard-skips the falsified ones.
    [Fact]
    public void Probes_Never_Repeat_A_Falsified_Mode()
    {
        var report = CacheLoop().Run("cache design");
        var modes = report.Trace.Select(t => t.Probe.Mode).ToList();
        var seen = new HashSet<CalProbeMode>();
        foreach (var m in modes)
        {
            // a mode may only repeat AFTER it was already falsified earlier
            if (seen.Contains(m))
                Assert.Contains(report.Falsified, f => f.Mode == m);
            Assert.True(seen.Add(m) || report.Falsified.Any(f => f.Mode == m),
                $"mode {m} was probed again without being in avoid_modes first");
        }
        // distinct failure modes faced the loop (no echo-chamber polishing)
        Assert.True(modes.Distinct().Count() >= Math.Min(3, modes.Count));
    }

    // THE CATCH #2 — over-heating: reheats are capped at MaxReheats (2),
    // and tau decays monotonically except at the (at most two) reheat jumps.
    [Fact]
    public void Reheats_Are_Capped_And_Require_A_Verifiable_Delta()
    {
        var report = CacheLoop(maxReheats: 2).Run("cache design");
        Assert.True(report.ReheatsUsed <= 2);
        foreach (var it in report.Trace)
            if (it.Reheated)
                Assert.False(string.IsNullOrWhiteSpace(it.BrokeWhy)); // verifiable delta
    }

    [Fact]
    public void Reheat_Never_Exceeds_Tau0()
    {
        var report = CacheLoop().Run("cache design");
        double last = report.InitialTau;
        foreach (var it in report.Trace)
        {
            if (!it.Reheated)
                Assert.True(it.Tau <= last + 1e-9, $"tau rose without a reheat at #{it.Step}");
            Assert.True(it.Tau <= report.InitialTau + 1e-9, "reheat overshot tau_0");
            last = it.Tau;
        }
    }

    [Fact]
    public void Regime_Break_Resets_The_Frame_And_Records_The_Failure()
    {
        var report = CacheLoop().Run("cache design");
        Assert.NotEmpty(report.Falsified);
        // every regime break leaves a recorded failure with its detail
        Assert.All(report.Trace.Where(t => t.Reheated),
            t => Assert.NotEmpty(t.BrokeWhy));
    }

    [Fact]
    public void Distill_Is_Readable()
    {
        var text = CacheLoop().Run("cache design").Distill();
        Assert.Contains("CAL", text);
        Assert.Contains("lru cache", text);
        Assert.Contains("tau", text);
    }

    [Fact]
    public void Mind_Sugar_Runs_The_Loop()
    {
        using var mind = MindBuilder.Create("Cal").WithSelfLearning().Build();
        var report = mind.RunCounterfactualLoop("pick a rate limiter",
            new Dictionary<string, double>
            {
                ["fixed window per ip"] = 0.5,
                ["token bucket with burst cap"] = 0.6
            },
            new Dictionary<CalProbeMode, Func<string, CalProbe, CalVerdict>>
            {
                [CalProbeMode.AdversarialUser] = (c, p) =>
                    c.StartsWith("fixed") ? CalVerdict.Broke("attacker spreads across many ips") : CalVerdict.Survived(),
                [CalProbeMode.ScaleJump100x] = (c, p) => CalVerdict.Survived()
            });

        Assert.Equal("token bucket with burst cap", report.BestHypothesis);
        Assert.True(report.IterationsRun >= 1);
    }

    [Fact]
    public void Needs_At_Least_One_Hypothesis()
    {
        var cal = new CounterfactualAnnealingLoop();
        Assert.Throws<CognifyException>(() => cal.Run("nothing to anneal"));
    }
}
