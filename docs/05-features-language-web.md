# 05 — Language, embeddings, web and export in depth (C# edition)

The language-adjacent feature families and the full export pipeline.

## Multilingual & translation (`WithMultilingual()`, `WithTranslation()`, `WithTranslator()`)

`Multilingual/` detects language per stimulus and adapts reply language;
the translation path handles phrase-level translation through the
learned language models (no cloud calls — it works from what the mind
has absorbed, which is why multilingual corpora in `TrainFile`
directly improve it). **Pairing:** multilingual + manners' per-culture
thanks norms for register-correct replies (08-P1).

## Embeddings (`WithEmbeddings()`)

`Embeddings/` provides the mind's encoder (`FeatureEncoder.cs` in
Learning/ feeds it) — text becomes vectors for associative memory
similarity, semantic similarity queries (`mind.SemanticSimilarity(...)`)
and clustering-style tools. Pure-local, deterministic.
**Pairing:** embeddings + theory-of-mind's knowledge state —
nearest-neighbor over known topics decides "build on it" vs "new
territory" (08-P4).

## Tool use (`WithTools()`)

`Tools/ToolRegistry.cs` is the registry: register plain C# functions
and the mind can call them in the tools phase when its reply needs
external action. **Pairing:** tool_use + collaboration's turn maps for
multi-actor workflows (08-P6).

## Web search & fetch (opt-in)

`WithWebSearch()` enables search, `WithAutoWebFetch()` enables page
absorption; results become percepts + memories, so web knowledge
compounds with local training. **Pairing:** web + `TrainFile` — fetch,
absorb, then fine-tune on the absorbed text (08-P6).

## Conversational templates

`mind.ApplyChatTemplate(...)` / `mind.GenerateChatTemplate(...)`
produce and consume chat-format text — the same template family the
GGUF export embeds, so what you test locally is what llama.cpp will
serve.

## Export pipeline (all real, all offline) — `Cognify.Export`

| Member | Produces |
| --- | --- |
| `MindExporter.ExportGgufForLlamaCpp(mind, path, options)` | runnable **gpt2-arch GGUF** for llama.cpp / llama-cpp-python / Unsloth |
| `MindExporter.ExportGguf(...)` | spec-compliant **GGUF v3** in the custom `cognify` architecture (full weight archive) |
| `MindExporter.ExportSafetensors(...)` + `SafetensorsSharding` | safetensors weights, sharded |
| `MindExporter.ExportTokenizer(...)` | tokenizer artifacts |
| `LlamaCppConfigWriter` | llama.cpp server/run configs |
| `GgufReader` (instance; parses in the constructor, throws `InvalidGgufException`) / `GgufDiagnostics.Inspect(path)` | inspect + sanity-check any GGUF |

`ExportOptions` fields that matter most: `ModelName`, `Description`,
`ContextLength`, `VocabSize`, `TokenizerFile`, `QuantizationType`,
`BatchSize`, `LearningRate`, `Epochs`, `SaveEvery` — the training knobs
are embedded as GGUF metadata so external fine-tuning tools inherit
coherent settings (chapter 02 §2.3). `LlamaCppGgufResult` reports
`TensorCount`, `VocabSize`, `Dim`, `Heads`, `Layers`, `ContextLength`,
`FileLength` — a checksum of what you exported vs what you configured.

## Serving the mind itself (no export)

`Cognify.Persistence.SqliteMindStore` persists the whole mind via
snapshots (`MindSnapshot.Capture(mind)` → `store.Save(snap)`; restore
with `MindBuilder.Restore(path)`), and
`MindBuilder.WithPersistence(path, autoSaveEveryCycles)` attaches it
with automatic checkpointing. This is the deployment path when you want
the mind to keep learning in production (chapter 08 P10).
