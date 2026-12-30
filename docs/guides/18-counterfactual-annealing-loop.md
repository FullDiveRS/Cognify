# 18. The Counterfactual Annealing Loop (CAL)

Round 34, python twin in `cognify/core/cal.py` of `src/Cognify/Core/CalLoop.cs`.
CAL improves across iterations instead of plateauing by alternating:

1. **Adversarial falsification** — each pass must survive a DIFFERENT
   failure mode than the last: a counterfactual probe (missing premise,
   inverted constraint, 100x scale jump, adversarial user, stale data,
   rival mechanism, edge boundary), never another "is this good?".
2. **Temperature-scheduled compression** — M_t carries only surviving
   invariants + falsified assumptions; low-utility hypotheses are
   evicted as tau cools.

## The two engineered catches (enforced, not optional)

- **Probe collapse** — the probe selector consults M_t.Falsified (the
  avoid_modes) and HARD-skips any mode already falsified; it prefers
  never-tried modes and rotates deterministically once all modes are
  consumed. `CounterfactualProbe(candidate, avoidModes)` is public so
  the catch is testable as an API.
- **Over-heating** — reheats are capped (`MaxReheats`, default 2, hard
  floor in the engine) and require a VERIFIABLE delta: a regime break
  with a concrete "broke why" from a verifier. A reheat jumps
  `tau = min(tau0, tau * 1.5)` and resets the core frame; above the cap
  the loop anneals the dead branch honestly instead of thrashing.

## Using it

```csharp
var report = mind.RunCounterfactualLoop("pick a rate limiter",
    new Dictionary<string, double> { ["fixed window"] = 0.5, ["token bucket"] = 0.6 },
    new Dictionary<CalProbeMode, Func<string, CalProbe, CalVerdict>> {
        [CalProbeMode.AdversarialUser] = (c, p) => ... });
Console.WriteLine(report.Distill());
```

```python
report = mind.run_counterfactual_loop("pick a rate limiter",
    {"fixed window": 0.5, "token bucket": 0.6},
    {CalProbeMode.ADVERSARIAL_USER: lambda c, p: ...})
print(report.distill())
```

Modes without a verifier auto-survive (honest: nothing to verify with).
The engine is deterministic — same inputs, same trace — so the avoid_modes
catch and the reheat cap are testable.
