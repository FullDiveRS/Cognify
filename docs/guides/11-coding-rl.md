# Guide 11 — Coding RL (round 27, C#)

A tiny, honest reinforcement signal for the coding loop: a bandit over
coding strategies whose per-(task, language, strategy) success rates are
recency-weighted from pass/fail outcomes, chosen epsilon-greedy.

## Enable it

```csharp
using Cognify.Core;
using Cognify.Extensions;

var mind = MindBuilder.Create("rl").WithCodingRL().Build();
var rl = mind.Module<CodingRLModule>()!;
// or: var rl = new CodingRLModule { Alpha = 0.3, Epsilon = 0.2 };
```

## The loop: choose → run → record

```csharp
var strategy = rl.Choose("sort", "python");   // template | transform | retry_with_fix
var ok = RunTests(strategy);                  // your coding-agent integration
var newRate = rl.Record("sort", "python", strategy, ok);
```

- Optimistic prior: unknown combos start at 0.5 so exploration is
  honest, not manufactured.
- `Alpha=0.3` weights recent outcomes; failures drive a strategy down
  fast, successes rebuild it slowly.
- `Epsilon=0.2` keeps trying alternatives even after convergence.

## Inspect the learned policy

```csharp
Console.WriteLine(rl.Report());
// coding-rl: best sort|python|template at 0.94 (23 trials); worst ...

Console.WriteLine(rl.Rate("parse", "go", "retry_with_fix"));
```

## Persist the policy

```csharp
var snap = rl.Snapshot();          // plain dictionary — put it in a snapshot
var rl2 = new CodingRLModule();
rl2.Restore(snap);
Assert.Equal(rl.Rate("sort", "python", "template"),
             rl2.Rate("sort", "python", "template"), 9);
```

## Wire it to the coding agent

Pair with the coding agent (guide 06): let the RL module choose the
strategy before `Addons.Agent.Run(...)`, record the outcome after your
tests run. The strategy space is small on purpose — the honest value is
the convergence data, not the sophistication.
