# 03 — Core features in depth (C# edition)

The always-on cognition of a `Cognify.Core.Mind`. Every section names
the real C# member; pairing pointers go to chapter 08.

## Personality (`mind.Personality`, builder `WithPersonality`)

Big-five traits (openness, conscientiousness, extraversion,
agreeableness, neuroticism) shaping reply tone, risk appetite and
phrasing. The C# idiom is options-style:

```csharp
var mind = new MindBuilder("a")
    .WithPersonality(p => p.Traits(openness: 0.9, extraversion: 0.7))
    .Build();
Console.WriteLine(mind.DescribeSelf());
```

`Personality/PersonalityModule.cs` + `BigFiveTraits.cs` hold the model.
Personality is read by the composer for tone and by the empathy skill
for opener choice. **Pairing:** with `WithHumanSkills()` the empathy
module's mood openers ride on top of the personality's tone (08-P2).

## Memory (`mind.Memory` — AssociativeMemory)

Short-term + associative store with importance weighting and decay.
Records are added automatically on every cycle and by `mind.Teach(...)`
/ `mind.Train(...)`; `Mind.Tick()` applies decay. Retrieved during the
recall step and quoted by the composer. **Pairing:** trust-building's
promise ledger persists naturally through the store (08-P9).

## Emotions (`mind.Emotions` — EmotionalState)

`Emotions/EmotionalState.cs` + `MoodEngine.cs` + `SlowMood.cs` track
current mood (fast state + slow mood), updated from stimulus text and
decayed by `Tick()`. Impulse responses (`ImpulseResponses.cs`) give
quick reactive flavor. **Pairing:** human-skills empathy reads the
USER's mood from text while Emotions tracks the MIND's state — together
they give validation-first replies that don't fake feelings (08-P3).

## Reasoning and thinking budgets

`WithReasoning()` + `WithThinking()` enable the reasoning stack
(`Reasoning/`, `Thinking/`). Control depth and spend:

```csharp
mind.SetThinkingBudget(ThinkingLevel.High, 220);
mind.SetInduction(true);            // induction (generalizing from examples)
```

`ThinkingLevel.Low / Medium / High / VeryHigh / Max` are the spend
levels; induction has its own switch. The reasoning trace of the last
cycle is available for debugging why a reply came out the way it did.
`mind.Ask(question)` runs the full question-answering path.
**Pairing:** intuition→deliberation handoff from human-skills maps onto
thinking-level bumping (08-P4).

## Goals (`mind.Goals` — GoalManager)

Active goals with progress; training reports learning automatically so
studying advances goals (`WithGoals()`). **Pairing:** coaching's
check-ins and habits' streaks consume goal state to phrase
accountability honestly (08-P8).

## Learning — three systems

1. **Instant layer** — `Train` / `TrainAll` / `TrainFile` facts, sayings
   and the number line (chapter 02).
2. **Self-learning** — `SelfLearningModule` + `SelfImprovementModule`
   grade spoken replies from implied feedback and feed the hybrid
   engine; `mind.Reinforce(...)` is the explicit feedback hook.
3. **Deep learning** — `TrainDeepModel` on the transformer (chapter 02)
   plus `MicroNet` for tabular-ish tasks.

**Pairing:** learning + coaching: after each session, coach phrasing
uses the graded history so encouragement reflects real progress (08-P8).

## Knowledge base and `Teach`

`mind.Teach("birds are animals")` parses and stores facts; duplicates
are not re-added. The KB is consulted by the composer and by reasoning
during recall — `Train()` calls the same parser, which is why corpus
files teach knowledge and conversation at once.

## Web (opt-in)

`WithWebSearch()` + `WithAutoWebFetch()` bring the outside in; fetched
pages become percepts and memories like any other stimulus, so web
knowledge compounds with local training. **Pairing:** serendipity's
adjacent-fact nudges can seed search queries for genuinely new angles
(08-P6).

## Curiosity and the fleet

`mind.CuriosityScanForTest(...)` scans skill coverage; the fifty-plus
fleet skills are builder toggles (`WithRhymeBook()`, `WithSplitBill()`,
…), and `mind.RegisterSkill(...)` adds skills at runtime. The fleet is
the same catalog as the python fork's 50-module set — chapter 06.
