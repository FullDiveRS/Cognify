# Guide 05 — Language, web and export, practically (C#)

Companion to [docs/05-features-language-web.md](../05-features-language-web.md).

## Multilingual + embeddings + tools

```csharp
using Cognify.Core;

var mind = MindBuilder.Create("poly")
    .WithMultilingual().WithEmbeddings().WithTools()
    .Build();
```

Register plain C# functions on the tool registry and the mind calls
them in the tools phase (docs/05 has the exact registry API).

## Web (opt-in)

```csharp
var mind = MindBuilder.Create("web")
    .WithWebSearch().WithAutoWebFetch()
    .Build();
```

Fetched pages become percepts + memories like any other stimulus.

## Export pipeline (all offline)

```csharp
using Cognify.Export;

var res = MindExporter.ExportGgufForLlamaCpp(mind, "mind-llamacpp.gguf",
    new ExportOptions { ModelName = "scribe", ContextLength = 64 });
var full = MindExporter.ExportGguf(mind, "mind-full.gguf");          // cognify arch
var st   = MindExporter.ExportSafetensors(mind, "mind.safetensors");
MindExporter.ExportTokenizer(mind, "tokenizer");

var gg = new GgufReader("mind-llamacpp.gguf");    // parses; throws on violations
GgufDiagnostics.Inspect("mind-llamacpp.gguf");
```

Serve with llama.cpp / llama-cpp-python / Unsloth — the file embeds the
chat template and sampling metadata.

## Persistence

```csharp
using Cognify.Persistence;

mind.Store!.Save(MindSnapshot.Capture(mind));
using var restored = MindBuilder.Restore("/path/mind.db");
```
