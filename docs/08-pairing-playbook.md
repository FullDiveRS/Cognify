# 08 — Pairing playbook: combining features into working systems

Single features are tools; pairs are workflows. Every pairing below
names the exact members involved and why the combination beats either
half alone. IDs (P1…P10) are stable — cross-reference them from other
chapters.

## P1 — Multilingual × manners: register-correct replies
**Members:** `enable_multilingual()` + `human_skills/manners`.
Detected language decides the words; manners' `politeness_register`
decides the register and `thanks_norm(culture)` the gratitude style.
Train multilingual corpora, then let manners handle the formality layer
the language model can't know.

## P2 — Personality × empathy: validation without faking
**Members:** `with_preset(...)` / `with_big_five(...)` + `empathy`.
Empathy reads the USER's mood; personality constrains the MIND's tone.
A calm_mentor preset with empathy's validate-then-help produces calm
validation; a curious_child preset with the same mood reading produces
gentle wonder instead. Same input, consistent-but-distinct voices.

## P3 — Emotions × empathy × self_care: honest pacing
**Members:** `with_emotions()` + `empathy` + `self_care`.
Emotions track the mind's own state; empathy reads the user's;
self_care's `load_budget` refuses overload and `cooldown_note` paces
intense cycles. Together: "I can tell this conversation is urgent
(their mood) and I'm at capacity (my budget) — here's the split plan."
No simulated feelings, just visible scheduling.

## P4 — Intuition × deliberation × reasoning levels
**Members:** `human_skills/intuition` + `deliberation` +
`set_reasoning_level`.
The System-1/System-2 handoff, wired to real budgets:
`intuition.escalate(conf, stakes)` returning True →
`mind.set_reasoning_level("high")` (budget 200) and run
`deliberation.assumptions_of` + `steelman` before answering; low-stakes
guesses stay at "low" (50). Calibration notes tell you when the ladder
is tuned wrong.

## P5 — Storytelling × audio × media: spoken mini-lessons
**Members:** `storytelling` + `enable_audio()` / media generation.
Arc a concept (`arc`, `explain_as_story`), render speech via the audio
path, and the GIF/imaging codecs can visualize the arc frame-by-frame.
Deterministic from the mind's seed.

## P6 — Web × serendipity × tool_use: the research loop
**Members:** `with_web_search()` + `serendipity` + `enable_tool_use()`.
Serendipity's `wonder_prompt` / `connection_hunt` generate the queries
no keyword list would; `search_web` / `explore_url` absorb the results
into memory; a registered tool writes the findings into your notes
system. `train_file` on the absorbed text moves it into instant
knowledge, `train_deep_model` moves it into generalization.

## P7 — Vision × theory_of_mind × storytelling: explain the picture
**Members:** `enable_vision()` + `theory_of_mind` + `storytelling`.
Vision produces the structural percept; ToM models what the VIEWER
likely believes/sees; storytelling wraps the explanation in an arc.
Use for tutoring materials and accessibility descriptions.

## P8 — Learning × goals × coaching × habits: the study partner
**Members:** `with_learning()` + `with_goals()` + `coaching` + `habits`.
Goals get progress from `report_learning` automatically as you train;
habits' `detect_pattern` finds when you actually study;
coaching's `check_in` phrases accountability from REAL goal state and
REAL streaks — no fabricated encouragement. `progress_bar` renders
honest arithmetic.

## P9 — Coding agent × trust_building × journal: accountable automation
**Members:** `enable_code()` agent + `trust_building` + the journal.
Before running a task, `trust_building.promise(task)`; after
`agent.run(...)` + journal review, `kept(task)` or `own_mistake(...)`
with the fix. The ledger + journal reconstruct exactly what happened —
trust as data, not vibes.

## P10 — Export × persistence: deploy and keep learning
**Members:** `export_gguf_llama_cpp` + `SqliteMindStore`.
Export the runnable GGUF for external serving (llama.cpp/Unsloth);
keep the SQLite mind as the continuously-learning source of truth;
re-export on a schedule. `read_gguf`/`diagnose_gguf` verify each
artifact; `score_fluency` compares the served model's outputs against
the living mind.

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

- `humor.taste_check` failing + empathy's frustrated opener: never joke
  into frustration — humor's timing_note exists for a reason.
- `self_care.graceful_decline` + negotiation win-win: a declined overload
  is not a negotiation; phase it, don't trade it.
- `boundaries.scope_check` denying + diplomacy softening: boundaries are
  policy; soften the WORDS, keep the NO.
- Web absorption without `train_file`: fetched text in memory alone
  decays; knowledge needs the instant layer to stick.
