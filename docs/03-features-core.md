# 03 — Core features in depth

The always-on cognition of a Mind. Every section names the real class,
the real methods, and one pairing pointer (→ chapter 08).

## Personality (`mind.personality`)

Big-five style traits (openness, conscientiousness, extraversion,
agreeableness, neuroticism) that shape reply tone, risk appetite and
phrasing. Set them three ways:

```python
from cognify import MindBuilder

# named presets: calm_mentor, curious_child, focused_analyst, resilient_optimist
mind = MindBuilder("a").with_preset("focused_analyst").build()
mind2 = MindBuilder("b").with_random_personality(seed=7).build()  # seeded drift
mind3 = (MindBuilder("c").with_big_five(openness=0.9, conscientiousness=0.4,
                                        extraversion=0.5, agreeableness=0.6,
                                        neuroticism=0.2).build())
```

`describe_self()` returns the mind's self-description in its own voice.
Personality is read by the composer for tone and by human_skills/empathy
for opener choice. **Pairing:** with `enable_human_skills()` the empathy
module's mood openers ride on top of the personality's tone (08-P2).

## Memory (`mind.memory` — AssociativeMemory)

Short-term + associative store with importance weighting and decay.
Records are added automatically on every cycle and by `teach()`;
`mind.memory` gives you recall queries, capacity via
`with_memory_capacity(n)`, and decay behavior on `Mind.Tick()`.
**Pairing:** trust_building's promise ledger persists naturally through
the store (08-P9); memories are retrieved during the cycle's recall step
and quoted by the composer.

## Emotions (`mind.emotions` — EmotionalState)

Current mood with valence/arousal, updated from stimulus text and decayed
by `Mind.Tick()`. `mind.feeling()` reports it in words;
`with_emotion_sensitivity(x)` tunes how strongly text moves it.
**Pairing:** human_skills/empathy reads the *user's* mood from text while
emotions tracks the *mind's* state — together they give validation-first
replies that don't fake the mind's own feelings (08-P3).

## Reasoning (`set_reasoning_level`, `reasoning_options`)

A real inference engine with levels `low → medium → high → veryhigh →
max` (token budgets 50/100/200/300/400), a ceiling
(`ReasoningCeiling.ONLY5` style), `max_inference_depth`, and induction
(`allow_induction`, `induction_threshold`). Control it live:

```python
mind.set_reasoning_level("high")
mind.set_reasoning_budget(150)
print(mind.reasoning_tokens_for("why did the build fail?"))
print(mind.last_thoughts)          # the trace of the last cycle
```

`mind.cot(question)` runs an explicit chain-of-thought. **Pairing:**
intuition→deliberation handoff from human_skills maps directly onto
level bumping: escalate("high") → set_reasoning_level("high") (08-P4).

## Goals (`mind.goals` — GoalManager)

Active goals with progress; `report_learning(n)` is fed automatically by
`teach()`/`train()` so studying advances goals. Configure with
`with_goals(...)`. **Pairing:** coaching's check-ins and habits' streaks
consume goal state to phrase accountability honestly (08-P8).

## Thinking budget (`set_thinking_budget`, `thinking_tokens_for`)

A separate budget for the thinking layer, independent from reasoning
level — spend more on hard prompts, cap it for latency. `mind.cot` and
the engine both respect it.

## Learning (`with_learning`, `mind.learner`, `mind.improvement`)

Three learning systems:

1. **Instant layer** — `train`/`train_file` facts, sayings, number line
   (chapter 02).
2. **Self-learning** — the SelfImprovement loop grades spoken replies
   from implied user feedback and feeds the hybrid engine
   (`mind.feedback(...)`, `mind.self_improve()`).
3. **Deep learning** — `train_deep_model` on the transformer (chapter 02)
   plus the compact DeepNet/MicroNet nets for tabular-ish tasks.

**Pairing:** learning + coaching: after each session, coach phrasing uses
the learner's graded history so encouragement reflects real progress
(08-P8).

## Knowledge base (`mind.kb`) and the parser

`mind.teach("birds are animals")` parses and stores facts and returns
what was learned — duplicates are not re-added. The KB is consulted by
the composer and by reasoning during recall. `train()` calls the same
parser, which is why corpus files teach knowledge and conversation at
once.

## Arithmetic (`mind.arithmetic`)

The number line taught by counting lines ("0, 1, 2, ..., 9") powers
exact arithmetic answers — a deliberately symbolic path alongside the
neural model, because learned counting beats hallucinated math.

## Web (opt-in)

`with_web_search()` + `mind.search_web(query)` and
`with_auto_web_fetch()` + `mind.explore_url(url)` bring the outside in,
with `explore_max_pages` capping fetches. Web results land as percepts
and memories like any other stimulus. **Pairing:** serendipity's
adjacent-fact nudges can seed search queries for genuinely new angles
(08-P6).

## Events (`mind.events`)

A real event bus (`fact_learned` and cycle events) — subscribe to drive
your own telemetry, logging or UI reactions without polling.
