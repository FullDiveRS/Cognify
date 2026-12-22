# 06 — Code capability, coding agent and the addon fleet in depth

The code family is one capability (`enable_code()`) with three layers:
code understanding, the coding agent, and the addon bundle + fleet.

## Code capability (`cognify/capabilities/code.py`)

Real AST analysis — detects code in stimuli, explains it, reviews it,
and generates small programs. `phase = "perceive"`: it runs on every
cycle and decides for itself whether the text contains code.

## The coding agent (`CodingAgentModule`, `cap.addons.agent`)

The plan → draft → audit → revise → verify → report loop:

```python
mind = MindBuilder("dev").enable_code().build()
cap = [c for c in mind.capabilities if c.name == "code"][0]
run = cap.addons.agent.run("write a helper that dedupes a list", cycle=1)
print(run.task_kind, run.language, len(run.steps), run.file_name)
```

Every run is journaled (`cap.addons.journal.record(cycle, kind, note)`)
and the produced file lands in the workspace map
(`cap.addons.workspace.add_file(name, lang, lines)`). The agent triggers
automatically on write/create/build/fix phrasing (`CodingAgentModule`'s
trigger regex) in C#; in python call it explicitly for control.

## Review & audit addons

The bundle ships code review tooling that flags: debug prints, TODO /
FIXME / XXX / HACK markers, hard tabs, trailing whitespace, builtin
shadowing (`def list(...)`), and long lines — the same checklist in both
forks. Reviews are deterministic and offline; wire them into CI or the
agent loop.

## The 44 llama.cpp-compatible addons (`llama_addons.py`)

Round 24 added 44 addons mirroring llama.cpp's feature surface, grouped
into families: context management (context cache, shifting, KV helpers),
sampling (temperature/top-p/top-k/min-p chains, mirostat, repetition
penalty), speculative decoding scaffolds, grammar-constrained decoding,
LoRA adapter slots, session save/load, and more. Each addon is a small
class with focused methods, pure-local; they compose into pipelines and
the whole set is covered by `tests/test_llama_addons.py` (15 tests).
They are the bridge vocabulary between Cognify's engine and llama.cpp
concepts — use them when porting a llama.cpp pipeline over.

## The 50-module skill fleet

Round 22 merged the fleet into the code capability's bundle: 50 small
modules covering text utilities (rhyme, opposites, synonyms, acronyms,
capital cities…), parsing helpers and playful knowledge skills. Access
them through the bundle; each is dependency-free and tested
(`tests/test_skill_fleet.py` in the merged suite).

## Journal + workspace

- `cap.addons.journal` — the patch/run journal: every recorded event has
  cycle, kind and note; read it to reconstruct what the agent did.
- `cap.addons.workspace` — the file map the agent produced; feed it to
  your build/test steps.

**Pairing:** agent + trust_building — after each task, log the agent's
report into the promise ledger so completions are tracked honestly
(08-P9).
