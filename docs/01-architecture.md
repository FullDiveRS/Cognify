# 01 — Architecture: how a Cognify Mind works

This chapter is the map for everything else in this documentation set.
Every name below is a real class or method in the code — python in
`CognifyPy/cognify/`, C# mirror in `Cognify/src/Cognify/`.

## The Mind

`Mind` (python `cognify/core/mind.py`, C# `Core/Mind.cs`) is the whole
system: a seedable, exportable, trainable cognitive agent. You build one
with `MindBuilder`, and everything else hangs off it:

| Mind member | What it actually is |
| --- | --- |
| `memory` | `AssociativeMemory` — short-term + associative recall with importance and decay |
| `emotions` | `EmotionalState` — current mood, valence/arousal, decays over `Mind.Tick()` |
| `goals` | `GoalManager` — active goals, report_learning() feedback |
| `personality` | Big-five style traits shaping reply tone and risk |
| `kb` | the knowledge base — parsed facts (`mind.teach("birds are animals")`) |
| `parser` | fact parser used by `teach()` and `train()` |
| `language_model` | the n-gram statistical model — instant, statistical fluency |
| `neural_language_model` | the `TransformerLM` — the trainable GPT-style network |
| `learner` / `improvement` | self-learning: grades replies, feeds the hybrid engine |
| `engine` | the hybrid response engine (statistical + neural blend) |
| `composer` | reply composer (sentence shapes from sayings + knowledge) |
| `events` | the event bus (`fact_learned`, cycle events) |
| `capabilities` | the enabled capability pack (vision, code, human_skills…) |
| `flags` | feature toggles (`mind.flags["web_search"]`…) |

## The cognitive cycle

Each `mind.observe(text)` / `mind.process(Stimulus...)` runs one cycle:

1. **Perceive** — capabilities in the `perceive` phase get the stimulus
   (vision reads pixels, code detects snippets, human_skills reads mood).
2. **Recall** — associative memory pulls related records; reasoning at the
   configured level (`low → medium → high → veryhigh → max`, budgets
   50/100/200/300/400 tokens) runs the inference chain.
3. **Feel** — emotional state updates from the text and feeds tone.
4. **Compose** — the engine blends the n-gram model, the transformer and
   the knowledge base into a reply; the composer shapes it in the mind's
   own sayings.
5. **Act / tools** — tool_use capabilities in the `tools` phase may run.
6. **Learn** — facts land in the KB, observations land in the language
   buffer, goals get progress reports, the self-improvement loop grades
   the reply.

`mind.last_thoughts` exposes the reasoning trace of the last cycle —
useful for debugging exactly why a reply came out the way it did.

## Two language models, one hybrid engine

Cognify trains and runs **two** language models side by side, and the
hybrid engine (`mind.engine`) blends them:

- **The statistical model** (`mind.language_model`) learns instantly from
  every line you observe/train — zero latency, perfect recall of shapes,
  but no generalization.
- **The neural model** (`mind.neural_language_model`, a `TransformerLM`)
  is a real GPT-style transformer (embeddings, attention blocks, FFN,
  Adam optimizer, gradient clipping) that deep-trains on everything the
  mind has observed — generalization, but it needs explicit training
  passes.

`mind.score_fluency(text)` scores a candidate wording under *both*
models — this is also how you should A/B your fine-tuning progress.

## The loop transformer (weight-tied depth)

`TransformerConfig.loop` (default 1) runs the same block stack multiple
times per pass — weight-tied recurrent depth. `loop=2` gives the model
"more thinking per token" without more parameters. Configure it in
`MindBuilder.with_transformer(lambda c: c)` (see chapter 02).

## Capabilities vs modules

- **Modules** (personality, memory, emotions, reasoning, goals, thinking,
  learning) are always-on cognition; the builder toggles them with
  `with_memory()`, `with_emotions()`, …
- **Capabilities** are pluggable perception/action packs with phases:
  `enable_vision()`, `enable_audio()`, `enable_code()`,
  `enable_embeddings()`, `enable_multilingual()`, `enable_media_generation()`,
  `enable_tool_use()`, `enable_human_skills()`. Each capability carries
  its own sub-bundle (the code capability holds the whole coding-agent
  addon bundle; the human_skills capability holds the twenty-module pack).

## Determinism and seeds

`MindBuilder(name).with_seed(7)` fixes the RNG for personality drift,
tokenizer merges, training shuffles and generation sampling — same seed,
same mind. `train_file(validation_split=…, split_seed=…)` is a
deterministic shuffle, so held-out lines are identical across runs.

## Where to next

- Building and training a model end-to-end: **chapter 02 — Model training bible**
- Every core feature in depth: chapters 03–07
- Combining features: **chapter 08 — Pairing playbook**
