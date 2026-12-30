# Guide 02 — Train, resume, fine-tune (C#)

Companion to [docs/02-model-training.md](../02-model-training.md).

## From corpus file to runnable GGUF

```csharp
using Cognify.Core;
using Cognify.Learning;
using Cognify.Export;

var mind = MindBuilder.Create("scribe")
    .WithTransformer(cfg => cfg with { Dim = 64, Heads = 2, Layers = 1, LearningRate = 0.02 })
    .Build();

var report = mind.TrainFile("corpus.txt", validationSplit: 0.2);
Console.WriteLine($"{report.Lines} lines, {report.FactsLearned} facts");

var deep = mind.TrainDeepModel(8);
Console.WriteLine($"loss {deep.InitialLoss:0.000} -> {deep.FinalLoss:0.000}");

var res = MindExporter.ExportGgufForLlamaCpp(mind, "scribe-llamacpp.gguf",
    new ExportOptions { ModelName = "scribe" });
Console.WriteLine($"{res.TensorCount} tensors");
```

## Validation means something

`validationSplit: 0.2` holds out 20% of the file; `report.ValidationLoss`
is cross-entropy in nats/token on lines the model never saw.

## Save and resume a mind

```csharp
using Cognify.Persistence;

mind.Store!.Save(MindSnapshot.Capture(mind));        // full checkpoint
using var restored = MindBuilder.Restore("/path/scribe.db");
```

Build with `.WithPersistence(path, autoSaveEveryCycles)` for automatic
checkpointing.

## Fine-tune with explicit knobs

```csharp
var rep = mind.TrainDeepModel(new TransformerTrainOptions
{
    Epochs = 30, LearningRate = 0.003, Decay = 0.95, Patience = 4,
});
Console.WriteLine($"early: {rep.StoppedEarly}");
```

Recipe: `TrainFile` on the new domain first, one moderate deep pass,
then re-score the ORIGINAL held-out lines (mixing beats unlearning).
A/B wording with `mind.ScoreFluency(text)`.
