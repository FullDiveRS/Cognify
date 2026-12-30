# 06 — Code capability, coding agent and the addon fleet in depth (C# edition)

The code family is one capability (`WithCode()` + `WithCodingAgent()`)
with three layers: code understanding, the coding agent, and the addon
bundle + fleet.

## Code capability (`Code/`)

Real AST-aware analysis — detects code in stimuli, explains it, reviews
it, and generates small programs. It runs in the perceive phase and
decides for itself whether the text contains code.

## The coding agent (`CodingAgent/CodingAgentModule.cs`)

The plan → draft → audit → revise → verify → report loop:

```csharp
using Cognify.CodingAgent;

var mind = MindBuilder.Create("dev").WithCode().WithCodingAgent().Build();
var agent = mind.Module<CodingAgentModule>()!.Addons;
var run = agent.Agent.Run("write a helper that dedupes a list", cycle: 1);
Console.WriteLine($"{run.TaskKind} {run.Language} steps:{run.Steps.Count}");
agent.Journal.Record(1, "doccheck", "verify run");
```

Modules are reached through the generic accessor
`mind.Module<T>()` (`HasModule<T>()` to probe); the coding-agent module
exposes `Addons` — `Agent` (the runner), `Journal`, `Workspace`, and
`Llama` (the 44-addOn bundle). Every run is journaled
(`Journal.Record(cycle, action, summary)`) and the produced file lands
in the workspace map. The agent triggers automatically on
write/create/build/fix phrasing; call it explicitly for control.

## Review & audit addons (`CodingAgent/AgentAddons.cs`)

The bundle ships code review tooling that flags: debug prints, TODO /
FIXME / XXX / HACK markers, hard tabs, trailing whitespace, builtin
shadowing (`def list(...)`), and long lines — the same checklist in both
forks. Reviews are deterministic and offline; wire them into CI or the
agent loop.

## The 44 llama.cpp-compatible addons (`Code/CodeAddons44.cs`)

Round 24 added 44 addons mirroring llama.cpp's feature surface,
grouped into families: context management (context cache, shifting, KV
helpers), sampling (temperature/top-p/top-k/min-p chains, mirostat,
repetition penalty), speculative decoding scaffolds,
grammar-constrained decoding, LoRA adapter slots, session save/load,
and more. Each addon is a small class with focused methods, pure-local;
they compose into pipelines and are the bridge vocabulary between
Cognify's engine and llama.cpp concepts — use them when porting a
llama.cpp pipeline over.

## The 50-module skill fleet (builder toggles + `RegisterSkill`)

The fleet is exposed as individual builder toggles — `WithRhymeBook()`,
`WithOpposites()`, `WithSynonyms()`, `WithAcronymMaker()`,
`WithCapitalCities()`, `WithMorse()`, `WithPigLatin()`, `WithLeetspeak()`,
`WithRomanNumerals()`, `WithPalindromeCheck()`, `WithPrimeCheck()`,
`WithGcdLcm()`, `WithPercentOf()`, `WithSplitBill()`, `WithTipCalc()`,
`WithDaysBetween()`, `WithWeekdayOf()`, `WithDateToday()`,
`WithNumberGuess()`, `WithDiceRoller()`, `WithCoinFlipper()`,
`WithRockPaperScissors()`, `WithJokeBook()`, `WithPunBook()`,
`WithRiddleBook()`, `WithMetaphors()`, `WithSimiles()`, `WithSpellingBee()`,
`WithWordCounter()`, `WithLetterCounter()`, `WithReadingTime()`,
`WithPluralizer()`, `WithShouter()`, `WithWhisperer()`, `WithBackwardsSpeaker()`,
`WithBinary()`, `WithColorMixing()`, `WithMagic()`, `WithEmojiBook()`,
`WithNicknameForge()`, `WithListBook()`, `WithCurrencyBook()`,
`WithLanguageBook()`, `WithPronounBook()`, `WithZodiac()`, `WithBirthstones()`,
`WithAcronymMeanings()`, `WithSecurity()`, `WithDataAnalytics()` and
friends. At runtime, `mind.RegisterSkill(...)` adds skills dynamically
and `mind.CuriosityScanForTest(...)` reports coverage gaps. Each is
dependency-free and covered by the test suite.

## Journal + workspace

- `Addons.Journal` — the patch/run journal: every recorded event has
  cycle, action and summary (`Size`, `LastPatch()`); read it to
  reconstruct what the agent did.
- `Addons.Workspace` — the file map the agent produced; feed it to
  your build/test steps.

**Pairing:** agent + trust-building — after each task, log the agent's
report into the promise ledger so completions are tracked honestly
(08-P9).
