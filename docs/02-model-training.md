# 02 — Model training bible: from scratch, existing models, fine-tuning (C# edition)

The complete guide to Cognify models in C#. Every snippet here was run
against the fork (`tests/`, `demo/`) before shipping. The three paths:

1. **From scratch** — build a mind, configure its transformer, feed it a
   corpus, deep-train, validate, export.
2. **Existing models** — resume a saved mind from the SQLite store,
   inspect GGUFs with `GgufReader`/`GgufDiagnostics`, serve in llama.cpp.
3. **Fine-tuning** — continued training with full knob control.

## 2.1 From scratch — the whole path

### Step 1: decide the architecture

```csharp
using Cognify.Core;
using Cognify.Learning;

var mind = MindBuilder.Create("scribe")
    .WithTransformer(cfg => cfg with
    {
        Dim = 96,            // embedding width
        Heads = 4,           // attention heads
        Layers = 3,          // transformer blocks
        Loop = 1,            // 2 = weight-tied recurrent depth
        ContextLen = 64,
        LearningRate = 0.02,
        MaxVocab = 4096,
    })
    .Build();
```

`MindBuilder.Create(name)` is the entry point (the builder is a static
factory). `TransformerConfig` is an immutable **record**, so the
`WithTransformer` hook customizes it with the record `with` expression
— fields (`Learning/Deep/`): `Dim`, `Heads`, `Layers`, `Loop`,
`ContextLen`, `FfnMult`, `Dropout`, `LearningRate`, `Seed`, `MaxVocab`,
`BatchSize`, `MaxWindowsPerEpoch`, `GradClip` plus the tokenizer slots.
`Loop` is the weight-tied recurrent depth — the same block stack runs
twice per pass for more depth without more weights.

### Step 2: give the mind a corpus

`mind.Train(text)` / `mind.TrainAll(lines)` do the instant pass: facts
("birds are animals") land in the knowledge base, counting lines teach
the number line, conversational lines become sayings — the sentence
shapes the mind can speak. `mind.Observe(text)` observes without
training semantics. Corpus files are one utterance per line; blank
lines and `#` comments are skipped.

### Step 3: train — the two passes

```csharp
var report = mind.TrainFile("corpus.txt", validationSplit: 0.2);
var deep = mind.TrainDeepModel(8);                     // or TrainDeepModel(options)
Console.WriteLine($"{report.Lines} lines, {report.FactsLearned} facts");
Console.WriteLine($"loss {deep.InitialLoss:0.000} -> {deep.FinalLoss:0.000}");
```

- `TrainFile(path, validationSplit, splitSeed)` — knowledge + vocabulary
  pass with a deterministic held-out validation split
  (`report.ValidationLoss` is cross-entropy in nats/token on the
  held-out lines — the generalization check).
- `TrainDeepModel(int epochs)` or `TrainDeepModel(TransformerTrainOptions)`
  — the gradient-descent pass on the transformer over everything
  observed.
- Batch/lab form: `ModelLab.Train(IEnumerable<string> texts,
  TransformerTrainOptions? options)` trains a transformer directly on
  your own text collection (`Learning/ModelLab.cs`).

`TransformerTrainingReport` carries `Epochs`, `Windows`, `InitialLoss`,
`FinalLoss`, `Parameters`, `Vocabulary`, `Duration` plus the loop
extras (learning rates, per-epoch losses, early-stop flag).

### Step 4: validate honestly

`validationSplit: 0.2` holds 20% of the file out of training and scores
it. If validation loss is much higher than training loss the model is
memorizing: add data or reduce capacity.

### Step 5: export

```csharp
using Cognify.Export;

var res = MindExporter.ExportGgufForLlamaCpp(mind, "scribe-llamacpp.gguf",
    new ExportOptions { ModelName = "scribe", ContextLength = 64 });
Console.WriteLine($"{res.TensorCount} tensors, {res.FileLength} bytes");
```

That file is a runnable gpt2-architecture GGUF — llama.cpp,
llama-cpp-python and Unsloth load it directly. The cognify-architecture
archive is `MindExporter.ExportGguf(...)`, safetensors via
`MindExporter.ExportSafetensors(...)` (with `SafetensorsSharding`), the
tokenizer via `MindExporter.ExportTokenizer(...)`, and llama.cpp server
configs via `LlamaCppConfigWriter`.

## 2.2 Existing models — resuming and inspecting

### Resume a saved mind (SQLite persistence)

The C# store is a single-mind snapshot store: build with persistence
attached (or construct one), capture, and restore later:

```csharp
using Cognify.Persistence;

var mind = MindBuilder.Create("scribe")
    .WithPersistence("/home/me/minds/scribe.db", autoSaveEveryCycles: 0)
    .Build();
mind.Store!.Save(MindSnapshot.Capture(mind));   // full checkpoint

// ... later, restore the whole mind from that file:
using var restored = MindBuilder.Restore("/home/me/minds/scribe.db");
```

`MindSnapshot` carries weights, memory, KB, goals, personality —
`MindBuilder.Restore(path)` returns the mind fully usable and continuable,
so "existing model" here means a *continuable* model, not a frozen
artifact. `autoSaveEveryCycles: N` checkpoints automatically every N
cycles. The store also exposes `SaveAsync`/`LoadAsync`/`Exists()`.

### Inspect any GGUF (yours or downloaded)

```csharp
using Cognify.Export;

var gg = new GgufReader("/tmp/r27_scribe.gguf");   // parses; throws on spec violations
Console.WriteLine($"{gg.Tensors.Count} tensors");
GgufDiagnostics.Inspect("/tmp/r27_scribe.gguf");    // sanity: magic, tensors, metadata
```

### Serve an exported model externally

```
llama-cli -m scribe-llamacpp.gguf -p "hello"
```

The GGUF embeds the chat template and sampling metadata; llama.cpp,
llama-cpp-python and Unsloth all load it as a stock gpt2 model.

## 2.3 Fine-tuning, in depth

Fine-tuning is **continued training of an already-trained mind** (plus
the external Unsloth loop). The knob set:

```csharp
var report = mind.TrainDeepModel(new TransformerTrainOptions
{
    Epochs = 40,
    LearningRate = 0.005,   // lower than the from-scratch rate
    Decay = 0.95,           // lr *= 0.95 after each epoch
    MinDelta = 1e-4,        // progress threshold (nats/token)
    Patience = 4,           // stagnant epochs before early stop
});
Console.WriteLine($"early: {report.StoppedEarly}");
```

Knob semantics: `LearningRate = null` keeps the config rate (set lower
when fine-tuning); `Decay` multiplies the LR each epoch (0.90–0.97 is
the useful band); `MinDelta` + `Patience` implement early stopping;
the report's per-epoch losses let you plot the run.

### A fine-tuning recipe that respects the two-model design

1. `TrainFile("new_domain.txt", validationSplit: 0.15)` — the instant
   layer absorbs the domain; validation loss is the baseline.
2. `TrainDeepModel(new TransformerTrainOptions { Epochs = 30,
   LearningRate = 0.003, Decay = 0.95, Patience = 4 })` — move the
   transformer gently toward the new distribution.
3. Regression check: re-score the ORIGINAL corpus's held-out lines and
   compare `ValidationLoss`; if it degraded, mix original data into the
   fine-tune corpus (mixing beats unlearning).
4. `mind.ScoreFluency("candidate")` — blended A/B before and after.

### Tokenizer growth during fine-tuning

New domains bring new words; `MaxVocab` is the ceiling. Watch
`report.Vocabulary` across runs.

### External fine-tuning via the exported GGUF

`ExportOptions` carries training metadata (`LearningRate`, `Epochs`,
`BatchSize`, `SaveEvery`, `QuantizationType`) so external tools inherit
coherent settings. Export → fine-tune in Unsloth/llama.cpp → serve; the
cognify-side mind stays the continuously-learning source of truth
(re-export on a schedule, chapter 08 P10).

### When to retrain vs fine-tune

| Situation | Move |
| --- | --- |
| New facts/sayings, same language | `Train` / `TrainFile` only |
| Same domain, more data | `TrainFile` + one moderate deep pass |
| New domain | mixed-corpus fine-tune (recipe above) |
| Behavior regression | lower `LearningRate`, raise `Patience`, mix data |
| Architecture change (`Dim`/`Layers`/`Loop`) | from-scratch retrain |

## 2.4 The small nets

`Learning/MicroNet.cs` — compact net with `Train(...)` for
classification/regression tasks where the transformer is overkill.
`Learning/Deep/` holds the transformer family (`TransformerLM`,
`TransformerTrainOptions`, the training report) and `WeightIO` handles
weight serialization. `SelfLearningModule` + `SelfImprovementModule`
grade spoken replies and feed the hybrid engine; `NextTokenModel` is the
lightweight predictor behind instant suggestions.
