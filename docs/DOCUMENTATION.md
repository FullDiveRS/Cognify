# Cognify (C# edition) — Documentation

**Cognify** is a .NET 8 cognitive-architecture library: a `Mind` kernel
surrounded by pluggable cognitive modules that let an AI **reason,
think, learn, feel emotions, remember, pursue goals, carry a
personality** — and optionally **see, hear, embed meaning, speak
languages, use tools, write and analyze code, and generate media** —
plus a full model pipeline: train a transformer, persist minds as
snapshots, and export runnable GGUF for llama.cpp / Unsloth.

This fork is the **C# edition**: every name and snippet below is real
C# in `src/Cognify/`. (The python twin lives in the separate
CognifyPy repository and has its own documentation.)

## In-depth chapters (round 27 — C# edition)

Every example in these chapters was compiled and executed against this
fork before shipping (12/12 PASS — see `scripts/finonext/DocCheck/`):

| Chapter | Covers |
| --- | --- |
| [01 — Architecture](01-architecture.md) | the Mind, the cognitive cycle, the two language models + hybrid engine, the loop transformer, modules/capabilities/the fleet, persistence |
| [02 — Model training bible](02-model-training.md) | models **from scratch** (`MindBuilder.Create` → record-`with` architecture → `TrainFile` → `TrainDeepModel` → validation → runnable GGUF export), **existing models** (`WithPersistence` + `MindSnapshot.Capture` / `MindBuilder.Restore`, `GgufReader`, llama.cpp serving), **fine-tuning in depth** (`TransformerTrainOptions`, regression-checked recipes, the export→Unsloth loop) |
| [03 — Core features](03-features-core.md) | personality (`WithPersonality(p => p.Traits(...))`), memory, emotions, thinking budgets (`ThinkingLevel`), goals, three learning systems, knowledge base, web, curiosity + fleet |
| [04 — Senses & media](04-features-senses-media.md) | vision (`See`/`LookAtImage`/`LookAtVideo`), audio (`Hear`/`EditAudio`/`SeparateAudio`), media generation, music, imaging/GIF/JPEG codecs, writing your own module |
| [05 — Language, web & export](05-features-language-web.md) | multilingual/translation, embeddings, tool registry, web search/fetch, chat templates, the full GGUF/safetensors export pipeline |
| [06 — Code & agent](06-features-code-agent.md) | AST analysis, the coding agent (`Module<CodingAgentModule>().Addons`), review addons, the 44 llama.cpp-compatible addons, the 50-toggle fleet |
| [07 — Human skills](07-features-human-skills.md) | the twenty human-like modules (`mind.Skills.Pack.Empathy`, `Pack.Intuition`, `Pack.Mentor`, …) |
| [08 — Pairing playbook](08-pairing-playbook.md) | ten feature pairings (P1–P10) with C# members, a quick-reference matrix, and anti-pairings |

## Build & run

```
dotnet build src/Cognify/Cognify.csproj      # the library (net8.0)
dotnet test                                  # the test suite
dotnet run --project demo                    # the demo console
```

(On machines with a trimmed SDK, build with
`-p:RunAnalyzers=false -p:EnableNETAnalyzers=false`.)

## 60-second quick start

```csharp
using Cognify.Core;
using Cognify.Learning;

var mind = MindBuilder.Create("scribe")
    .WithTransformer(cfg => cfg with { Dim = 64, ContextLen = 32 })
    .Build();

mind.Train("birds are animals\n2 + 2 = 4\nhello, how can I help you today?\n");
var deep = mind.TrainDeepModel(4);
Console.WriteLine(mind.Observe("what are birds?").Text);
Console.WriteLine(mind.ScoreFluency("birds are animals"));
```

Training from a corpus file, persistence and export:

```csharp
var report = mind.TrainFile("corpus.txt", validationSplit: 0.2);
mind.Store!.Save(MindSnapshot.Capture(mind));        // full checkpoint
using var restored = MindBuilder.Restore("/path/mind.db");

var res = MindExporter.ExportGgufForLlamaCpp(mind, "mind-llamacpp.gguf",
    new ExportOptions { ModelName = "scribe" });
// runnable gpt2-arch GGUF: llama-cli -m mind-llamacpp.gguf
```

## Builder cheat sheet

- **Cognition:** `WithMemory WithEmotions WithReasoning WithGoals
  WithThinking WithPersonality WithSelfLearning WithAllModules WithModule`
- **Senses/media:** `WithVision WithAudio WithMediaGeneration WithMusic`
- **Language/web:** `WithEmbeddings WithMultilingual WithTranslation
  WithTranslator WithWebSearch WithAutoWebFetch WithTools`
- **Code:** `WithCode WithCodingAgent WithSecurity WithDataAnalytics`
- **Human skills:** `WithHumanSkills`
- **The fleet (50+ small skills, one toggle each):** `WithRhymeBook
  WithOpposites WithSynonyms WithAcronymMaker WithCapitalCities WithMorse
  WithPigLatin WithLeetspeak WithRomanNumerals WithPalindromeCheck
  WithPrimeCheck WithGcdLcm WithPercentOf WithSplitBill WithTipCalc
  WithDaysBetween WithWeekdayOf WithDateToday WithNumberGuess WithDiceRoller
  WithCoinFlipper WithRockPaperScissors WithJokeBook WithPunBook
  WithRiddleBook WithMetaphors WithSimiles WithSpellingBee WithWordCounter
  WithLetterCounter WithReadingTime WithPluralizer WithShouter WithWhisperer
  WithBackwardsSpeaker WithBinary WithColorMixing WithMagic WithEmojiBook
  WithNicknameForge WithListBook WithCurrencyBook WithLanguageBook
  WithPronounBook WithZodiac WithBirthstones WithAcronymMeanings …`
- **Persistence:** `WithPersistence(path, autoSaveEveryCycles)`

## Where the truth lives

- `src/Cognify/Core/Mind.cs` / `MindBuilder.cs` — the kernel and builder
- `src/Cognify/Learning/` — `ModelLab`, `MicroNet`, self-learning;
  `Learning/Deep/` — `TransformerLM`, `TransformerConfig`,
  `TransformerTrainOptions`
- `src/Cognify/Export/` — `MindExporter`, `LlamaCppGgufExporter`,
  `GgufReader`, `GgufDiagnostics`, safetensors
- `src/Cognify/Persistence/` — `SqliteMindStore`, `MindSnapshot`
- `src/Cognify/Skills/HumanSkills.cs` — the twenty human-like modules
- `src/Cognify/CodingAgent/` — `CodingAgentModule`, `AgentBundle`
- `FEATURES.md`–`FEATURES4.md`, `HUMANSKILLS.md`, `IMPROVEMENTS.md` —
  per-round feature history
- `tests/Cognify.Tests/` — the behavioral contract, feature by feature
