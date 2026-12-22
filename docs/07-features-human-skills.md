# 07 — The twenty human-like skill modules in depth

Round 25's `human_skills` capability (`enable_human_skills()`): twenty
modules modeling human skills, python `cognify/capabilities/human_skills.py`,
C# `src/Cognify/Skills/HumanSkills.cs`. Access: `cap.pack.<module>` on
python, `mind.Skills.Pack.<Module>` on C#. Full catalog with per-method
checks lives in `HUMANSKILLS.md`; this chapter adds the usage depth.

## Reading people

**empathy** — `read_mood(text)` returns `(mood, why)` from wording cues
(repetition, punctuation, worry words): frustrated / confused / grateful /
anxious / neutral. `validate_then_help(text, help)` renders the
validation-first reply. The mood is honest about being heuristic — the
`why` names the cue.

**theory_of_mind** — `infer_intent(question)` models the asker by
question FORM: how→steps, why→cause, can-you→request (politeness
wrapper). `knowledge_state(known_topics, q)` decides "build on it" vs
"new territory".

**common_sense** — `check(text)` scans claims against everyday priors
(gravity, melting, astronomy, turn-taking) and returns
`(principle, why)` violations; `everyday_report(text)` speaks them.
Priors are DATA — extend the table, don't fork the code.

## Judging and deciding

**intuition** — `fast_guess(pattern)` returns a LOW-confidence guess
(0.55) with an explicit verify-me flag; `escalate(confidence, stakes)`
sends anything high-stakes or below 0.6 to deliberation;
`calibration_note()` reports hits/total.

**deliberation** — `tradeoff_table(options, criteria)` builds the matrix
to fill; `assumptions_of(plan)` surfaces implicit assumptions ("deploy"
assumes the build passes); `steelman(claim)` states the strongest
opposing case.

**wisdom** — `second_order(action)`, `regret_check(choice)`,
`longview_note(decision)`: effects-of-effects, reversibility preference,
what compounds.

**negotiation** — `interests_vs_positions(demands)` splits demands from
underlying needs; `winwin(a, b)` phases the overlap; `batna_note(alts)`.

## Speaking and teaching

**diplomacy** — `soften` (blunt→tactful, content unchanged),
`refuse_gracefully(request, why, alternative)`, `face_saving(correction)`.

**mentor** — `socratic(question)` asks before answering;
`hint_ladder(problem)` never reveals the answer; `level_gauge(answers)`
picks drills vs challenges.

**storytelling** — `arc(points)`, `explain_as_story(concept, analogy)`,
`hook_for(topic)`.

**humor** — `pun_on(topic)` (or honest silence), `taste_check(joke)` hard
guard on sensitive topics, `timing_note(place)`.

**manners** — registers per context, `turn_taking_queue` (questions
first), per-culture thanks norms.

**improvisation** — `yes_and`, `fill_gap` (placeholders always marked),
`constraint_embrace`.

## Working with yourself

**self_care** — `load_budget(sizes, capacity)` refuses overload honestly;
`graceful_decline(task)` proposes tomorrow/trim-scope;
`cooldown_note(cycles)`.

**boundaries** — `scope_check(request)` with declared out-of-scope
winning; `refuse_with_alternative`; `scope_statement()`.

**trust_building** — promise ledger (`promise`/`kept`/`ledger()`),
`confidence_calibrate(claim, evidence)` (0 sources → "I believe, not
confirmed"), `own_mistake(error, fix)`.

**habits** — `detect_pattern(events)`, `suggest_routine(pattern)`,
`streak_report(days)` with honest trailing-run math.

**coaching** — `check_in(goal, days_since)`, `progress_bar(done, total)`,
`plateau_advice(stuck_days)` (change ONE variable).

**collaboration** — `turn_map(speakers)`, `agreement_summary(discussion)`,
`conflict_surface(a, b)`.

**serendipity** — `adjacent_fact`, `wonder_prompt`, `connection_hunt`.

## The capability in the cycle

`HumanSkillsCapability.perceive()` reads mood + commonsense hits from
every text stimulus and returns a Percept with `attributes["mood"]` — so
the composer and personality modules can consume the reading without
calling the pack directly. In C#, `HumanSkillsModule.Process` does the
same and exposes `LastMood` / `LastCommonSenseHits`.

## Extend, don't fork

Every module keeps its knowledge in small tables (cues, priors, puns,
soften pairs). The designed extension point is the table — add rows for
your domain; the logic stays stable and the tests keep passing.
