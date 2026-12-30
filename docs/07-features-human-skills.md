# 07 — The twenty human-like skill modules in depth (C# edition)

`WithHumanSkills()` on the builder enables the twenty human-like skill
modules — C# `src/Cognify/Skills/HumanSkills.cs`, namespace
`Cognify.Skills`. Access: `mind.Skills.Pack.<Module>` (PascalCase:
`Pack.Empathy`, `Pack.Intuition`, `Pack.Mentor`, …). The full catalog
with per-method checks lives in `HUMANSKILLS.md`; this chapter adds the
usage depth. Method names are PascalCase mirrors of the python fork.

## Reading people

**Empathy** — `ReadMood(text)` returns the mood and why it was inferred
(frustrated / confused / grateful / anxious / neutral) from wording
cues; `ValidateThenHelp(text, help)` renders the validation-first reply.
The mood is honest about being heuristic — the `why` names the cue.

**TheoryOfMind** — models the asker by question FORM: how→steps,
why→cause, can-you→request (politeness wrapper); the knowledge-state
check decides "build on it" vs "new territory".

**CommonSense** — scans claims against everyday priors (gravity,
melting, astronomy, turn-taking) and reports the violated principle with
the why. Priors are DATA — extend the table, don't fork the code.

## Judging and deciding

**Intuition** — fast guesses are LOW-confidence (0.55) with an explicit
verify-me flag; `escalate` sends anything high-stakes or below 0.6 to
deliberation; calibration notes report hits/total.

**Deliberation** — tradeoff tables to fill, implicit assumptions of a
plan surfaced, and `steelman` states the strongest opposing case.

**Wisdom** — second-order effects, regret checks (reversibility
preference), longview notes (what compounds).

**Negotiation** — interests vs positions, win-win phasing, BATNA notes.

## Speaking and teaching

**Diplomacy** — soften (blunt→tactful, content unchanged), refuse
gracefully with an alternative, face-saving corrections.

**Mentor** — socratic questions before answers, hint ladders that never
reveal the answer, level gauges picking drills vs challenges.

**Storytelling** — arcs, explain-as-story, hooks.

**Humor** — puns (or honest silence), a hard guard on sensitive topics,
timing notes.

**Manners** — registers per context, turn-taking (questions first),
per-culture thanks norms.

**Improvisation** — yes-and, gap filling (placeholders always marked),
constraint embracing.

## Working with yourself

**SelfCare** — load budgets that refuse overload honestly, graceful
declines proposing tomorrow/trim-scope, cooldown notes.

**Boundaries** — scope checks with declared out-of-scope winning,
refusal with alternatives, scope statements.

**TrustBuilding** — the promise ledger (promise/kept/ledger),
confidence calibration (0 sources → "I believe, not confirmed"),
owning mistakes with fixes.

**Habits** — pattern detection, routine suggestions, streak reports
with honest trailing-run math.

**Coaching** — check-ins, progress bars (real arithmetic), plateau
advice (change ONE variable).

**Collaboration** — turn maps, agreement summaries, conflict surfaces.

**Serendipity** — adjacent facts, wonder prompts, connection hunts.

## The capability in the cycle

The human-skills capability reads mood + commonsense hits from every
text stimulus in the perceive phase and exposes them (`LastMood`,
`LastCommonSenseHits`) so the composer and personality modules can
consume the reading without calling the pack directly.

## Extend, don't fork

Every module keeps its knowledge in small tables (cues, priors, puns,
soften pairs). The designed extension point is the table — add rows for
your domain; the logic stays stable and the tests keep passing.
