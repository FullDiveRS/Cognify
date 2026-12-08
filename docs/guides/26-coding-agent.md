# 26 — Coding agent

> **C#:** `src/Cognify/CodingAgent/CodingAgentModule.cs` · **Python:** not ported (the analyzer/scaffold half lives in Python's code capability, [25 — Code](25-code.md)) · **Tests:** `CapabilityPackTests`

## What it is

A self-contained code-writing pipeline: **PLAN → DRAFT → AUDIT → REVISE → VERIFY**. A request like *"write a python class for a robot"* is recognized automatically and run through the five stages, each recorded in a trace the mind can show. Part of the capability packs — **C#-only** in this release (Order 16, perception band, right after code at 46's sibling band).

## The five stages

1. **PLAN** — `DetectLanguage` (python / typescript / javascript / csharp; python by default) and `DetectTask` (`class`, `function`, `script`) from the natural-language request.
2. **DRAFT** — `DraftCode` emits a clean scaffold for the language+task pair (doc comments, `__init__`/constructor, a `run`/`Main` entry).
3. **AUDIT** — `AuditCode` runs the static checks, each finding carrying severity, line, message and a concrete `FixHint`: string/comment-aware bracket balance, debug prints left in, TODO/FIXME/XXX/HACK markers, shadowing of Python builtins (`def list(…)`), tab indentation, trailing whitespace, lines beyond `CodingAgentOptions.LongLineLimit` (default 100), missing docstrings. Findings are severity-ranked and deduplicated: `AuditFinding(Severity, Line, Message, FixHint)`.
4. **REVISE** — `ReviseCode` applies the safe repairs mechanically — strips trailing whitespace, converts tabs to spaces, adds a docstring stub — and returns the new source plus exactly what it applied.
5. **VERIFY** — a Python compile gate: `VerifyPython` currently returns null in the C# build (the gate is delegated to the CognifyPy twin, which owns Python execution), so VERIFY today only lowers confidence (0.85 → 0.5) when a review stage fails; the four earlier stages carry the pipeline.

## What comes back

The spoken reply carries the code; the full trace, findings and final source ride in `context.Bag`: `"coding_agent.trace"`, `"coding_agent.findings"`, `"coding_agent.code"` (source tag `"coding-agent"`).

```csharp
using var dev = MindBuilder.Create("Dev").WithCodingAgent(o => o.LongLineLimit = 120).Build();
var reply = dev.Ask("write a python class for a robot");
Console.WriteLine(reply.Content);
```

## Options & defaults

`CodingAgentOptions`: `Enabled = true`, `LongLineLimit = 100`, fluent `.Enable(bool)`.

## Python twin

**Pack not ported.** Python's `code` capability already provides language detection, scaffolds and the string-aware analyzer — the missing piece is the five-stage agent loop with audit/revise/verify bookkeeping (parity matrix in [DOCUMENTATION.md §12](../DOCUMENTATION.md)).

## Gotchas

- The audit is deliberately conservative: it repairs only mechanical issues and *reports* the rest with fix hints.
- LongLineLimit is an audit threshold, not a hard error — findings are advisory.
- Without the twin's compile gate, VERIFY is a confidence adjustment, not a correctness proof.
