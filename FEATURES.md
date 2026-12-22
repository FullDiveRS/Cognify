# Cognify — 50 invented features

Fifty capabilities invented for the Cognify mind, grouped into five layers.
Everything stays inside the project's rules: from scratch, zero external
libraries, both forks (C# + Python) in parity. Items marked **[R10]** are
implemented in Round 10 (this round); the rest are the backlog, ordered by
layer. Items that overlap something Cognify already does are annotated.

## A. Inner life — emotion, motivation, self-regulation

1. **[R10] Slow mood** — a baseline feeling that drifts over many cycles
   (events nudge it, it decays toward neutral) and colors everything the
   mind does. Distinct from the per-cycle appraisal the mind already runs.
2. **[R10] Mood-congruent recall** — the same memory soup surfaces
   differently depending on mood: a low mood pulls bittersweet memories up
   first, a good mood surfaces the bright ones.
3. **[R10] Deliberate forgetting** — under load the mind prunes its
   weakest traces into an archive: not deletion, but demotion (strong
   matches can still raise an archived memory).
4. **Empathy mirror** — infer the user's emotional state from their words
   and adjust the reply's warmth and pacing before composing.
5. **Coping repertoire** — repeated frustration switches strategy
   automatically: simplify the answer, ask a clarifying question, slow down.
6. **[R10] Curiosity engine** — the mind notices words it uses but cannot
   explain, scores the information gap, and creates a goal to close it;
   teaching the word satisfies the goal.
7. **Boredom detection** — repetitive input lowers engagement; the mind
   seeks novelty (asks about an open curiosity goal instead of echoing).
8. **Arousal from the senses** — loud sounds and bright flicker in native
   media raise alertness for the next few cycles (bridges Round 9 → mood).
9. **Emotional coloring of speech** — word choice shifts with current
   state (tense mind answers tersely; happy mind elaborates).
10. **Emotional timeline** — a compact per-cycle mood journal, queryable
    ("how has this session felt?").

## B. Memory & time

11. **[R10] Prospective memory** — "when someone mentions money, remind me
    about rent": future input that matches the trigger fires the reminder.
12. **Autobiographical timeline** — episodic memories indexed by cycle
    time; "what happened earlier" walks the index backward.
13. **Consolidation replay** — idle cycles re-summarize old episodes into
    semantic facts, like sleep does (feeds the n-gram + transformer).
14. **Memory reconsolidation** — a recalled memory becomes editable for
    one cycle, then re-stored (the mind can update its past).
15. **Associative chains** — free-association walks: memory → memory →
    memory, each hop by shared token or co-recall history.
16. **Semantic graph** — facts as nodes and typed edges ("is-a", "part-of")
    with spreading-activation retrieval. (The AssociativeNetwork is the
    seed; this generalizes it with edge types.)
17. **Context-dependent recall** — retrieval weighted by topic tags of the
    current conversation, not just token overlap.
18. **Mind diff** — compare two snapshots: new words, dropped memories,
    changed emotions, learned dialogues.
19. **Checkpoint time travel** — named snapshot versions with rollback and
    "fork a mind from checkpoint X".
20. **Forgetting curve calibration** — fit the decay rate so recall
    performance matches a spaced-repetition schedule the operator sets.

## C. Language — understanding and expression

21. **[R10] Typo-tolerant understanding** — unknown input tokens fold to a
    vocabulary neighbor at edit distance ≤ 1 before retrieval, so "helo"
    finds the greeting arc. One character of noise no longer breaks recall.
22. **[R10] Morphology & etymology** — decompose unknown words into known
    morphemes (un + happy) and answer from the parts when the whole is
    unknown: "unhappy means not happy".
23. **Coreference tracking** — resolve "it/he/they" against the last few
    turns so follow-up questions ("where was it?") land correctly.
24. **Contradiction detector** — a new fact that conflicts a stored fact
    raises doubt, asks which is true, and remembers the resolution.
25. **Idiom handler** — figurative phrases ("raining cats and dogs") route
    to a literal-meaning table instead of the fact parser.
26. **Code-switch routing** — detect the language mid-sentence and answer
    in the language of the question (builds on the multilingual module).
27. **Reading-comprehension mode** — ingest a short story, track
    characters/events, then answer questions about it (feeds item 23).
28. **[R10] Length governor** — answer length matches question weight:
    "hi" gets one sentence, a multi-clause question earns three.
29. **Echo guard** — never repeat the same reply structure twice in a row;
    vary openings and cadence.
30. **Register switch** — formal / casual / poetic output profiles layered
    on the response composer.

## D. Reasoning — thinking tools

31. **Scratchpad arithmetic** — explicit multi-step working memory with
    visible intermediate values (the thinking ladder, but for numbers).
32. **Causal chain builder** — "because" links stored as edges; forward
    chaining answers "what follows if X?".
33. **Counterfactual simulator** — "what if X?" branches a tiny world
    model: copy relevant facts, flip X, propagate consequences.
34. **Abduction mode** — given an observation, rank stored facts by how
    well they explain it; answer with the best explanation and its rivals.
35. **Debate module** — two internal personas argue a question with
    different personalities; a judge step picks the stronger case.
36. **Planner** — means-ends analysis over active goals with obstacle
    detection ("to learn X I first need Y").
37. **[R10] Confidence calibration** — track predicted confidence against
    actual outcomes and report a Brier score, so the mind learns when its
    own certainty is trustworthy.
38. **Self-questioning** — generate quiz questions from own facts, answer
    them, and grade the answers (training data the mind makes for itself).
39. **Analogy frames** — "A is to B as C is to ?" completed from learned
    pairs (frame retrieval over the dialogue book).
40. **Decision journal** — choices recorded with reasons and later
    outcomes, closing the loop into the self-improvement module.

## E. Self & social — metacognition and dialogue

41. **[R10] Self-model** — a capability registry (skills with proficiency
    and evidence) that answers "can you X?" honestly: yes with proof, or
    "not yet" with what would be needed.
42. **Skill proficiency self-assessment** — each skill's level estimated
    from usage outcomes (right answers, corrected mistakes).
43. **Error diary** — remember own mistakes and the correction; matching
    situations pull the correction up before answering.
44. **Introspection report** — generate a self-description from live state:
    current goals, mood, knowledge size, recent mistakes.
45. **[R10] Explanation trace** — "why did you say that?" renders the
    decision path of the previous cycle (what fired, what was recalled,
    confidence, mood).
46. **User modeling** — per-user name, preferences and style memory; the
    mind adapts formality and detail per person.
47. **Conversation threads** — topic-stacked context so returning to an
    earlier thread restores its facts (builds on conversation tracking).
48. **Turn-taking policy** — when input is idle or trivial, stay silent
    instead of forcing a reply.
49. **Repair behavior** — detect own confusing replies (low confidence,
    user repeats the question) and self-correct unprompted.
50. **Dream mode** — idle-time replay: re-tokenize trained media, replay
    dialogues with augmentation, and consolidate — the mind rehearses
    while the operator is away.

## Round-10 implementation map

| # | Feature | C# | Python |
|---|---------|----|--------|
| 1, 2 | SlowMood + mood-congruent recall | `Emotions/SlowMood.cs` | `emotions/slow_mood.py` |
| 3 | Deliberate forgetting | `Memory/LoadPruner.cs` | `memory/load_pruner.py` |
| 11 | Prospective memory | `Memory/ProspectiveBook.cs` | `memory/prospective.py` |
| 6 | Curiosity engine | `Goals/CuriosityEngine.cs` | `goals/curiosity.py` |
| 21 | Typo tolerance | `Learning/InputRepair.cs` | `learning/input_repair.py` |
| 22 | Morphology | `Learning/InputRepair.cs` | `learning/input_repair.py` |
| 28 | Length governor | `Core/ResponseGovernor.cs` | `core/response_governor.py` |
| 37 | Calibration | `Learning/CalibrationTracker.cs` | `learning/calibration.py` |
| 41 | Self-model | `Core/SelfModel.cs` | `core/self_model.py` |
| 45 | Explanation trace | `Core/DecisionTrace.cs` | `core/decision_trace.py` |

All wired through the cognitive cycle in `Mind.Process` as fallback-level
fast paths (trained dialogue always wins over the built-ins) plus small
public APIs (`mind.Mood`, `mind.AddReminder`, `mind.RegisterSkill`,
`mind.ExplainLastResponse()`, `mind.ForgetWeakest()`, `mind.CalibrationReport()`).

## Rounds 11-14 implementation map

| Round | Feature | C# | Python |
|-------|---------|----|--------|
| 11 | Working-memory buffer | `Memory/WorkingMemory.cs` | `memory/working.py` |
| 11 | Consolidation (REM-style) | `Mind.Consolidate` | `Mind.consolidate` |
| 11 | Coreference resolution | `Memory/Coreference.cs` | `memory/coreference.py` |
| 11 | Debate (two personas) | `Reasoning/Debate.cs` | `reasoning/debate.py` |
| 11 | Dreams | `Mind.Dream` | `Mind.dream` |
| 11 | Error diary | `Learning/ErrorDiary.cs` | `learning/error_diary.py` |
| 12 | Social triggers + tone | `Emotions/SocialTriggers.cs`, `User` | `emotions/social.py`, `user.py` |
| 12 | Identity + gender | `Core/MindIdentity.cs` | `core/identity.py` |
| 12 | Conflict handling | `Emotions/ConflictHandler.cs` | `emotions/conflict.py` |
| 12 | User model (about me) | `Core/UserModel.cs` | `core/user_model.py` |
| 12 | Repair acknowledgment | `Learning/MistakeNote.cs` | `learning/mistake_note.py` |
| 13 | Knowledge boundaries | `Core/BoundaryPolicy.cs` | `core/round13_builtins.py` |
| 13 | Calendar sense | `Core/CalendarSense.cs` | `core/round13_builtins.py` |
| 13 | Emotion-aware style | built-in band | `core/round13_builtins.py` |
| 13 | Dream journal | `Learning/DreamJournal.cs` | `core/round13_builtins.py` |
| 14 | Humor | `Core/JokeBook.cs` | `core/round14_builtins.py` |
| 14 | Politeness protocol | `Core/Politeness.cs` | `core/round14_builtins.py` |
| 14 | Goal reflection | built-in band | `core/round14_builtins.py` |
| 14 | Inner monologue | `Mind.Stream` replay | `_last_thoughts` replay |
| 15 | Input guards (silence/duplicate/breadth) | `Core/InputGuard.cs` | `core/round15_builtins.py` |
| 15 | Preference book | `Core/PreferenceBook.cs` | `core/round15_builtins.py` |
| 15 | Social protocol (empathy/celebration/thanks) | `Core/SocialResponses.cs` | `core/round15_builtins.py` |
| 15 | Abbreviation expansion | `Learning/InputRepair.cs` | `core/round15_builtins.py` |
| 16 | Quick math (words/units/percent/dates, self-checked) | `Core/QuickMath.cs` | `core/round16_builtins.py` |
| 16 | Joke feedback + apology + patience | `Core/SocialResponses.cs` | `core/round16_builtins.py` |
| 17 | Quiz mode + spaced repetition | `Core/QuizBook.cs` | `core/round17_builtins.py` |
| 17 | Summary/list/compare + contradictions + citations | built-in band | `core/round17_builtins.py` |
| 18 | Ranked recall + topic index + digests | `Memory/RecallRanker.cs` | `memory/recall_ranker.py` |
| 18 | Reinforcement + spacing + tags | `Memory/MemoryModule.cs` | `memory/memory.py` |
| 18 | Attribution + freshness citations | built-in band | `core/mind.py` |
| 19 | Hypotheses/steelman/assumptions | `Core/HypothesisBook.cs` | `core/round19_builtins.py` |
| 19 | Step math + uncertainty labels | `Core/StepMath.cs` | `core/round19_builtins.py` |
| 19 | Analogy + cause chains | `Core/RelationalReasoning.cs` | `core/round19_builtins.py` |
| 19 | Names/small talk/boundary/definitions/progress | `Core/NameBook.cs` et al. | `core/round19_builtins.py` |
| 20 | Spelling confidence + template rotation | `Core/Round20Helpers.cs` | `core/round20_builtins.py` |
| 20 | Third-party facts + echo audit | `Core/Round20Helpers.cs` | `core/round20_builtins.py` |
| 22 | The fleet: 50 micro-modules + 6 addons | `Fleet/*.cs` | `core/fleet_*.py` |

Design rules carried since round 10: trained dialogues outrank built-ins;
self-directed questions (goals, monologue, date, dream journal) answer
outside the fallback band; world-knowledge boundaries never hijack
"your X" questions, tools or morphology; any turn that grew the knowledge
base is acknowledged regardless of reply style.
