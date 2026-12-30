# 08 — Pairing playbook (C# edition)

Single features are tools; pairs are workflows. Every pairing below
names the exact C# members involved and why the combination beats
either half alone. IDs (P1…P10) are stable — cross-reference them from
other chapters. The python fork implements the same pairings; see its
edition of this chapter for python spellings.

## P1 — Multilingual × manners: register-correct replies
**Members:** `WithMultilingual()` + `Pack.Manners`.
Detected language decides the words; manners' register decides the
formality and per-culture thanks norms the gratitude style. Train
multilingual corpora, then let manners handle the formality layer the
language model can't know.

## P2 — Personality × empathy: validation without faking
**Members:** `WithPersonality(...)` + `Pack.Empathy`.
Empathy reads the USER's mood; personality constrains the MIND's tone.
The same mood reading through different trait sets produces
consistent-but-distinct voices — calm validation from calm traits,
gentle wonder from curious ones.

## P3 — Emotions × empathy × self-care: honest pacing
**Members:** `WithEmotions()` + `Pack.Empathy` + `Pack.SelfCare`.
Emotions track the mind's own state; empathy reads the user's;
self-care's load budget refuses overload and cooldown notes pace
intense cycles. Together: "I can tell this is urgent (their mood) and
I'm at capacity (my budget) — here's the split plan." No simulated
feelings, just visible scheduling.

## P4 — Intuition × deliberation × thinking budgets
**Members:** `Pack.Intuition` + `Pack.Deliberation` +
`mind.SetThinkingBudget(...)`.
The System-1/System-2 handoff, wired to real budgets: when
intuition's escalate fires (high stakes or confidence below 0.6), bump
`SetThinkingBudget(ThinkingLevel.High, 220)` and run deliberation's
assumptions + steelman before answering; low-stakes guesses stay at
`ThinkingLevel.Low`. Calibration notes tell you when the ladder is
tuned wrong.

## P5 — Storytelling × audio × media: spoken mini-lessons
**Members:** `Pack.Storytelling` + `WithAudio()` / `WithMediaGeneration()`.
Arc a concept, render speech via the audio path, and the GIF/imaging
codecs can visualize the arc frame-by-frame. Deterministic from the
mind's configuration.

## P6 — Web × serendipity × tool use: the research loop
**Members:** `WithWebSearch()` + `Pack.Serendipity` + `WithTools()`.
Serendipity's wonder prompts / connection hunts generate the queries no
keyword list would; search and auto-fetch absorb the results into
memory; a registered tool writes the findings into your notes system.
`TrainFile` on the absorbed text moves it into instant knowledge,
`TrainDeepModel` moves it into generalization.

## P7 — Vision × theory of mind × storytelling: explain the picture
**Members:** `WithVision()` + `Pack.TheoryOfMind` + `Pack.Storytelling`.
Vision produces the structural percept; ToM models what the VIEWER
likely believes/sees; storytelling wraps the explanation in an arc.
Use for tutoring materials and accessibility descriptions.

## P8 — Learning × goals × coaching × habits: the study partner
**Members:** `WithLearning()` (self-learning) + `WithGoals()` +
`Pack.Coaching` + `Pack.Habits`.
Goals get progress automatically as you train; habits' pattern
detection finds when you actually study; coaching's check-ins phrase
accountability from REAL goal state and REAL streaks — no fabricated
encouragement. Progress bars render honest arithmetic.

## P9 — Coding agent × trust-building × journal: accountable automation
**Members:** `WithCode()` + `WithCodingAgent()` + `Pack.TrustBuilding`
+ the journal.
Before running a task, record the promise; after
`Module<CodingAgentModule>().Addons.Agent.Run(...)` + journal review,
mark it kept or own the mistake with the fix. The ledger + journal
reconstruct exactly what happened — trust as data, not vibes.

## P10 — Export × persistence: deploy and keep learning
**Members:** `MindExporter.ExportGgufForLlamaCpp` +
`SqliteMindStore` / `WithPersistence(...)`.
Export the runnable GGUF for external serving (llama.cpp/Unsloth);
keep the SQLite mind as the continuously-learning source of truth
(auto-save every N cycles); re-export on a schedule.
`GgufReader`/`GgufDiagnostics` verify each artifact; `ScoreFluency`
compares the served model's outputs against the living mind.

## Pairing matrix (quick reference)

| Want | Pairing |
| --- | --- |
| Kind but honest replies | P2 + P3 |
| Deep analysis on demand | P4 |
| Multimodal tutoring | P5 + P7 |
| Autonomous research | P6 |
| Habit-forming study partner | P8 |
| Trustworthy coding automation | P9 |
| Production deploy that learns | P10 |
| Culture-correct tone | P1 |

## Anti-pairings (what NOT to combine)

- A failed humor guard + empathy's frustrated opener: never joke into
  frustration — humor's timing notes exist for a reason.
- `Pack.SelfCare` graceful decline + negotiation win-win: a declined
  overload is not a negotiation; phase it, don't trade it.
- `Pack.Boundaries` scope denial + diplomacy softening: boundaries are
  policy; soften the WORDS, keep the NO.
- Web absorption without `TrainFile`: fetched text in memory alone
  decays; knowledge needs the instant layer to stick.
