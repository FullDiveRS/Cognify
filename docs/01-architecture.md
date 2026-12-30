# 01 — Architecture: how a Cognify Mind works (C# edition)

This is the C# edition of the documentation set. Every name below is a
real type or member in `src/Cognify/` — namespaces `Cognify.Core`,
`Cognify.Learning`, `Cognify.Skills`, `Cognify.Export`,
`Cognify.Persistence` and friends. The python fork (`CognifyPy`) has the
same architecture; only the spelling differs.

## The Mind

`Cognify.Core.Mind` (`src/Cognify/Core/Mind.cs`) is the whole system: a
seedable, exportable, trainable cognitive agent built by
`Cognify.Core.MindBuilder`. The main members:

| Mind member | What it actually is |
| --- | --- |
| `Memory` | `AssociativeMemory` — short-term + associative recall with importance and decay |
| `Emotions` | `EmotionalState` — current mood, decays over `Mind.Tick()` |
| `Goals` | `GoalManager` — active goals, learning progress |
| `Personality` | big-five traits shaping tone and risk |
| `KnowledgeBase` | parsed facts (`mind.Teach(...)` / training) |
| `LanguageModel` | the statistical model — instant fluency |
| `NeuralLanguageModel` | the `Cognify.Learning.TransformerLM` — the trainable transformer |
| `SelfLearning` / `SelfImprovement` | the self-learning + improvement loop |
| `Skills` | the human-skills capability (`Skills.Pack` + the fleet) |
| `Capabilities` | enabled capability packs (vision, audio, code, media…) |

Main surface (`Mind.cs`): `Observe`, `Ask`, `Process`,
`ObserveDialogue`, `Train`, `TrainAll`, `TrainFile`, `TrainDeepModel`,
`Tick`, `DescribeSelf`, `ScoreFluency`, `ApplyChatTemplate`,
`GenerateChatTemplate`, `See` / `LookAtImage` / `LookAtVideo`, `Hear`,
`EditAudio`, `SeparateAudio`, `DescribeVoice`, `SemanticSimilarity`,
`RegisterSkill`, `Reinforce`, `CalibrationReport`, `ConfidenceTrend`,
`SetGender`, `SetPronouns`, `SetInduction`.

## The cognitive cycle

Each `Observe(text)` / `Process(Stimulus)` runs one cycle: perceive
(capability packs in the perceive phase) → recall (associative memory +
reasoning at the configured level) → feel (emotional update) → compose
(hybrid engine blends statistical model, transformer and knowledge) →
act/tools → learn (facts, language buffer, goal progress, self-grading).

## Two language models, one hybrid engine

- **The statistical model** learns instantly from every trained line —
  perfect recall of shapes, no generalization.
- **The neural model** (`TransformerLM`, `Learning/Deep/TransformerLM.cs`)
  is a real GPT-style network deep-trained by
  `mind.TrainDeepModel(...)` or `ModelLab.Train(texts, options)` —
  generalization, explicit passes.

`mind.ScoreFluency(text)` scores a candidate wording under the blend —
use it to A/B fine-tuning progress (chapter 02).

## The loop transformer (weight-tied depth)

`Cognify.Learning.TransformerConfig.Loop` (default 1) runs the same
block stack multiple times per pass — weight-tied recurrent depth, more
"thinking" per token without more parameters. Configure it through
`MindBuilder.WithTransformer(cfg => { ...; return cfg; })`.

## Capabilities, modules and the fleet

- **Modules** are always-on cognition: `WithMemory()`, `WithEmotions()`,
  `WithReasoning()`, `WithGoals()`, `WithThinking()`, `WithPersonality()`,
  `WithSelfLearning()`, `WithModule(...)`; `WithAllModules()` turns on the
  full set.
- **Capabilities** are the sense/action packs: `WithVision()`,
  `WithAudio()`, `WithCode()`, `WithCodingAgent()`, `WithEmbeddings()`,
  `WithMultilingual()`, `WithTranslation()`, `WithMediaGeneration()`,
  `WithMusic()`, `WithTools()`, `WithWebSearch()`, `WithAutoWebFetch()`,
  `WithDataAnalytics()`, `WithSecurity()`, `WithHumanSkills()`.
- **The fleet** is exposed as individual toggles — fifty-plus small
  skills, each with its own builder method (`WithRhymeBook()`,
  `WithPigLatin()`, `WithMorse()`, `WithCapitalCities()`,
  `WithSplitBill()`, `WithRomanNumerals()`, …). At runtime the mind can
  also register skills dynamically with `mind.RegisterSkill(...)`.
  `mind.CuriosityScanForTest(...)` finds skill coverage gaps.

## Determinism and persistence

`WithPersistence(path, autoSaveEveryCycles)` attaches a SQLite store —
the mind can auto-save its whole state on a cycle cadence (chapter 02
§2.2). Seeds flow through builder configuration; the same configuration
and corpora produce the same model.

## Where to next

- Building and training a model end-to-end: **chapter 02 — Model training bible (C#)**
- Every core feature in depth: chapters 03–07
- Combining features: **chapter 08 — Pairing playbook**
