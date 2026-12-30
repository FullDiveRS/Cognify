# Guide 08 — Pairing playbook, practically (C#)

Companion to [docs/08-pairing-playbook.md](../08-pairing-playbook.md).
IDs (P1…P10) match the chapter.

## P1 — multilingual × manners
```csharp
var mind = MindBuilder.Create("m1").WithMultilingual().WithHumanSkills().Build();
```
Detected language decides the words; the manners module decides the
register and gratitude style.

## P2 — personality × empathy
```csharp
var mind = MindBuilder.Create("m2")
    .WithPersonality(p => p.Traits(openness: 0.9, extraversion: 0.7))
    .WithHumanSkills().Build();
```
Empathy reads the USER's mood; personality constrains the MIND's tone.

## P3 — emotions × empathy × self-care: honest pacing
Emotions track the mind's state, empathy reads the user's, self-care's
load budget refuses overload — visible scheduling, no simulated feelings.

## P4 — intuition × deliberation × thinking budgets
```csharp
var guess = pack.Intuition.QuickGuess(q);
if (guess.Escalate)
    mind.SetThinkingBudget(ThinkingLevel.High, 220);   // System-2 on demand
pack.Deliberation.FillTradeoffs(q);
```

## P6 — web × serendipity × tools: the research loop
Serendipity generates the queries; search + auto-fetch absorb results;
a registered tool files them; `TrainFile` makes the knowledge stick.

## P8 — learning × goals × coaching × habits: the study partner
Goals progress as you train; habits detect real study patterns; coaching
phrases accountability from REAL state — no fabricated encouragement.

## P9 — coding agent × trust-building × journal
```csharp
pack.TrustBuilding.Promise("dedupe helper by today");
var run = mind.Module<CodingAgentModule>()!.Addons.Agent
            .Run("write a dedupe helper", cycle: 1);
mind.Module<CodingAgentModule>()!.Addons.Journal
    .Record(run.Cycle, "task", run.TaskKind);
```

## P10 — export × persistence: deploy and keep learning
```csharp
MindExporter.ExportGgufForLlamaCpp(mind, "serve.gguf", new ExportOptions());
mind.Store!.Save(MindSnapshot.Capture(mind));   // the learning source of truth
```
Re-export on a schedule; `GgufReader`/`GgufDiagnostics.Inspect` verify
artifacts.
