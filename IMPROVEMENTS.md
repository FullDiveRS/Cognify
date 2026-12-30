# Improvements in this fork

Branch: `improvements/1.2-fixes-and-features` (based on upstream `main` @ 39ae6ba)

## 1. Fixed the broken build (the 1.2 merge left `Cognify.csproj` uncompilable)

The upstream `1.2-beta` merge shipped two parallel web stacks in `Cognify.Tools`:

- the **old stack** in `WebFetchTool.cs` (its own `WebPage` record, `WebPageReader`,
  an HttpClient-based `WebExplorer`),
- the **new stack** in `WebExplorer.cs` (`WebPage` with links, `WebExploration`,
  `IWebPageFetcher`, `HtmlRead`, a fixture-friendly `WebExplorer`, `WebExploreTool`),

and lost a type in the process: `WebExplorationOptions` was referenced but defined
nowhere, and `Mind.WebLearn.cs` was committed **empty**. Result: 7 compile errors —
the repository as published does not build. Tests reference APIs that did not exist
(`Mind.ExploreWeb`, `Tools.WebPageFetcher`, `Tools.Exploration(...)`).

Fixes:

- Deleted the duplicated old-stack classes; `WebFetchTool` now reads through the
  unified `IWebPageFetcher` + `HtmlRead` primitives.
- Added the missing `WebExplorationOptions` (fluent: `.Pages(n)`, `.Follow(bool)`,
  `.Explore(bool)`, `.Chars(n)`; defaults `MaxPages = 2`, clamped 1..6).
- Wired the option/config surface the tests expect.

## 2. Unified web stack — one fetcher, three consumers

`Mind.ExploreUrl`, `Mind.ExploreWeb`, `WebFetchTool`, `WebExploreTool` and the
search exploration all run on the same `IWebPageFetcher` + `HtmlRead` core now.
A custom fetcher (cache, offline mirror, test fixtures) plugged into
`Tools.WebPageFetcher` reaches every reader.

## 3. New: `WebExplorer.ExploreSite(startUrl, focus?)`

Same-host, breadth-first site reading with focus steering — the behavior the old
stack promised, rebuilt on the new stack: follows internal links whose address or
anchor text best matches the suggestion (with the plural/singular fold, so
"flowers" matches a "Flower" link), bounded by `WebExplorationOptions.MaxPages`,
skips unreadable pages instead of failing, never leaves the starting host.

## 4. New: `mind.ExploreWeb(url)`

Mind-level single-page reader (complement to `SearchWeb` and `ExploreUrl`):
reads one page — the readable text, not a snippet — and learns from it (memories
with source `"web"`, distilled facts, next-token LM training). Accepts
scheme-less URLs (`site.example/wiki/Flower`). Manual-only, like the rest of the
web surface.

## 5. New: search reads into the best result ("I also read into ...")

After a successful search the mind now fetches the top-ranked pages (bounded by
the exploration page budget) until one is readable **and** actually matches the
query on title/text — a url that merely contains the query word does not count.
An unreadable first result gives the second one its chance; a brand-dominated
first hit can no longer starve the real article of attention. The page text is
remembered as `Web page: ...` memories, distilled into facts and fed to the LM.
Switch: `WithWebSearch(t => t.Exploration(e => e.Explore(false)))`.

## 6. Honest bot-UA fallback restored

The old stack carried a fix the new stack had lost: sites such as Wikimedia 403
spoofed-Chrome requests from datacenter IPs but serve a descriptive bot agent.
`HttpWebPageFetcher` retries once with `CognifyBot/2.1 (+repo url)` on 403/429/503.

## 7. Configuration surface

- `ToolOptions.WebPageFetcher` — plug an `IWebPageFetcher` into every web reader.
- `ToolOptions.WebExploration` + fluent `ToolOptions.Exploration(e => ...)`.
- `WebFetchTool(timeout, maxChars, fetcher)` — fixture-friendly.
- The `web-explore` tool is now registered by `WithWebSearch()` alongside
  `web-search`/`web-fetch` (it is manual-only, so nothing changes inside the
  cognitive cycle).

## Tests

- All pre-existing web tests (`WebExplorerTests`, `WebSearchTests`,
  `ConversationalWebTests`, `ToolUseTests`) pass.
- New `ExploreSiteTests` (8 tests, offline fixtures): focus steering with the
  plural fold, same-host guard, page cap and follow switch, unreadable-page
  resilience, options clamping, and the mind-level `ExploreUrl` learning path.
- Known pre-existing issue (not from this fork): `TrainingTests.Words_And_Meanings_Corpus_Trains_All_Lines_As_Facts`
  trains a 1186-line corpus through the deep LM and exceeds several minutes on a
  slow machine; `TransformerTests` also needs ~2.5 min. Everything else runs in seconds.


## Round 2: more features, optimisations and compatibility fixes

### Media (commit `ea1637f`)
- AVI writer: correct frame sizes and index padding (files now pass `ffprobe`), MJPEG stream settings.
- GIF decoding fixed; `MediaFileStore` keeps generated clips next to the other artefacts.
- Generation intent matching is case-insensitive and tolerant of extra words; `fps` and `size` options added.
- WAV writer emits a valid extensible header; pulse waveform added.

### Code tools (commit `9ffe673`)
- Generated C# scaffolds compile: usings first, namespace last (or omitted / custom via `CodeOptions.Namespace`).
- Identifier builder keeps underscores, drops filler words and SQL engine names, guards against keywords, and follows each language's casing.
- New SQL dialect option (`CodeOptions.WithSqlDialect`): PostgreSQL (default), MySQL, SQL Server, SQLite.
- TypeScript templates; fenced code blocks (``` and ~~~ with an info string) are analysed line by line; the analyzer is string- and comment-aware.
- 47 code tests in `CodeTests` + `CodeCompatibilityTests`; generated JS passes `node --check`, Python passes `py_compile`.

### Imaging (this commit)
- PNG: adaptive per-scanline filtering (`PngCodec.Encode(image, adaptive)`), 15x smaller files on the sample image; decoding of 1/2/4/8/16-bit grayscale, RGB, palette, gray-alpha and RGBA, interlaced (Adam7).
- JPEG decoding (new `JpegCodec`): baseline and progressive, grayscale and YCbCr, 4:4:4 / 4:2:2 / 4:2:0, restart markers, EXIF orientation, truncation detection. Decoded pixels match Pillow within IDCT rounding (max diff 3 on baseline files).
- JPEG export (`JpegCodec.Encode`, `ImageIO.Encode(image, ImageFormat.Jpeg)`, `ImageIO.EncodeJpeg`): baseline 4:2:0 files that Pillow and ffprobe accept.
- BMP: BITMAPCOREHEADER and INFOHEADER, 1/4/8-bit palettes, 24/32-bit, top-down rows. PNM: P1-P6 including ASCII and 16-bit samples.

### Known limitations
- Our JPEG encoder produces valid but soft images: mean absolute error against the source is about 22 at quality 85 (libjpeg reaches about 3). The DCT and Huffman stages are correct; the remaining loss was not isolated in this round.
- Progressive decoding agrees with Pillow within a mean error of about 2 (max 9); one 33x17 progressive sample still fails with an "undecodable Huffman code".

## Round 3: byte-level tokenization (fast mode) and tokenizer files

### The model tokenizes bytes (`ModelTokenizer.ByteLevel`)
- `TransformerConfig.Tokenizer` — set it with `MindBuilder.WithTransformer(c => c with { Tokenizer = ModelTokenizer.ByteLevel, ByteTokenizer = trained })`. The transformer then tokenizes raw UTF-8 bytes directly: a byte-to-id map with no lowercasing, no regex and no dictionary lookups, so tokenizing is much faster and no text is ever out of vocabulary.
- The vocabulary is fixed at 260 pieces (4 specials + 256 bytes) plus trained merges; observation never grows it and encode/decode is lossless for any language, script or emoji.
- Generation, scoring, prediction and training streams all use the byte path, and generation decodes pieces back through UTF-8 (real text, spaces included). Snapshots carry the mode and merges (`ConfigFromJson`/`TryRestore` round-trip byte-mode models).
- `HybridNextToken` blends only word-level neural halves — byte pieces cannot mix with word n-gram candidates.

### Training a tokenizer (`ByteLevelTokenizer`)
- `ByteLevelTokenizer.Train(corpus, mergeCount)` — byte-level BPE: repeatedly merges the most frequent adjacent piece pair (deterministic tie-breaks), with a lossless byte fallback for unseen text.
- `Save(path)` / `Load(path)` — the native `cognify_tokenizer.json` file: merges stored in the GPT-2-style byte↔unicode map so any byte value round-trips through JSON.
- Piece ids: 0..3 specials (same ids as the word vocabulary), 4..259 single bytes, 260+ learned merges.

### Export mode that uses a tokenizer file
- `MindExporter.ExportOptions.TokenizerFile` — the export bundle ships exactly the tokenizer in that file (native byte file, Hugging Face tokenizer.json or a plain vocab.json, read back by `TokenizerExporter.LoadVocab`) instead of rebuilding a vocabulary from the corpus. Ideal for exporting a fine-tuned model with the same tokenizer it trained with.
- `MindExporter.ExportOptions.ByteLevelTokenizer` (+ `ByteMerges`, default 256) — trains the byte tokenizer on the mind's corpus and exports it. The bundle gains `tokenizer/cognify_tokenizer.json`, and `tokenizer.json` becomes an HF BPE model with the ByteLevel pre-tokenizer (loadable with HF `tokenizers`).
- `config.json` records the mode under `export_options.tokenizer`.

17 new tests in `ByteTokenizerTests`; the export, deep-learning, hybrid, persistence and learning suites were re-run (112 tests) with no regressions.

## Round 4: the model workshop (train, translate, byte-edit weights) and five capability packs

### Weight import/export/translation (`Learning/WeightIO.cs`)
- **Readers**: `SafetensorsReader` (F64/F32/F16/BF16/I64/I32/I16/I8/U8/BOOL; BF16 widens to F32), `NumpyIo` (.npy v1/v2 headers, C and Fortran order; .npz zip archives; writes float32 .npy/.npz), `GgufWeights` (byte-based GGUF with F32/F16 and block-dequantized Q8_0). The path-based `Cognify.Export.GgufReader` stays as-is for export diagnostics; this is the byte-level complement.
- **`WeightStore`** — the byte-addressable weight container: every tensor lives in one little-endian float32 buffer, editable **per weight** (`Set` assigns, `AddWeight` nudges) or **per BYTE** (`SetByte`/`GetByte` patch one raw byte — bytes 0-3 of weight *i* are `4i..4i+3`). Serializes to the compact `.cogw` binary (`ToBytes`/`FromBytes`).
- **`ByteWeightTable`** — one modifiable weight per byte (0-255): `Assign`/`Add`/`Get`/`Scale`, JSON round-trip.
- **`ExternalWeightTranslator.Translate`** — translates external checkpoint tensors into a live `TransformerLM`: GPT-2 AND Llama-style name aliases, orientation fixes (GPT-2 Conv1D `[in,out]` transposed), the fused QKV split into wq/wk/wv, vocabulary reconciliation (checkpoint rows padded with small noise or truncated to the model's vocabulary), everything else skipped and reported. `TransformerLM.ApplyTensors` does the shape-checked write (and resets Adam).
- **`WeightBridge`** — snapshots a model into a `WeightStore` (`ModelToWeightStore`), writes single-weight or single-byte edits back (`ApplyWeightStore`).

### The model workshop (`Learning/ModelLab.cs`)
- **`ModelLab.Train`** — feeds texts to an existing model and runs full training passes; **`FineTune`** continues a trained model at a reduced learning rate (optimizer reset, early stopping after 2 stagnant epochs) so new material blends in instead of overwriting.
- **`AttachFeature` / `PredictFeature`** — trains a `FeatureHead` (softmax regression) on the model's OWN embeddings: a new capability grafted onto the trained model WITHOUT touching its base weights.
- **`Checkpoint` / `Restore`** — one JSON file with the serialized model, all feature heads and the byte weights; a checkpoint restores its own architecture (a fresh model is built from the snapshot's config when the lab's current one doesn't match).
- **`TransformerLM.SetByteWeights` / `ByteWeights`** — the per-byte inference bias: a byte table flattened to the vocabulary biases single bytes at prediction/generation time without touching trained weights; persisted in snapshots (`LmDto.ByteWeights`).
- **`TransformerLM.EncodeTextPublic` / `EmbeddingRow` / `FromSnapshot`** — public read access for feature heads and checkpoint-driven model construction.

### Five capability packs
| Module | Namespace | What it does |
|---|---|---|
| Agentic coding | `Cognify.CodingAgent` | PLAN → DRAFT → AUDIT → REVISE → VERIFY: scaffolds functions/classes/scripts, audits with static checks (bracket balance, shadowed builtins, debug prints, TODOs, docstrings, long lines), applies the safe repairs, exposes the trace in the response |
| Data analytics & research | `Cognify.DataAnalytics` | RFC-4180-ish CSV/TSV parsing with delimiter sniffing, per-column stats, Pearson correlations, least-squares regression with r², z-score outliers, frequency-keyed document summaries |
| Music generation | `Cognify.Music` | Mood → chord progression (5 moods), intro/verse/chorus/outro structure, melody walking chord tones, bass + arpeggio voices — rendered to 16-bit WAV through its own synth voices AND a Type-1 Standard MIDI File; deterministic per seed |
| Cyber security (defensive) | `Cognify.Security` | 11 defensive audit rules (SQLi concatenation, eval/exec, shell=True, os.system, untrusted pickle/yaml.load, hardcoded credentials, weak hashing, disabled TLS, XSS sinks, non-crypto token RNG) each with severity + concrete fix; leetspeak-aware password strength; log screening for brute-force bursts and repeated errors |
| Real-time translation & transcription | `Cognify.Translation` | Offline phrasebook + word-dictionary translation (EN ↔ ES/FR/DE/ZH, phrase-first with coverage report), an incremental `StreamTranslator`; small-vocabulary speech-command recognition — frame features (energy, ZCR, 8 Goertzel tone bins), energy VAD segmentation, band-constrained DTW against enrolled templates |

### Builder surface
- `MindBuilder.WithCodingAgent / WithDataAnalytics / WithMusic / WithSecurity / WithTranslation` (+ option records in `MindConfig`), all five in `WithAllModules`, `KnownCapabilities` and validation.
- The deliverable-producing packs respond through the standard `ResponseDraft` path; details ride in `context.Bag`.

### Python twin parity — status correction (2026-12-08)
An earlier session reports porting the workshop and the five packs to CognifyPy (commit `ed61f08`: `cognify.learning.weight_io`, `cognify.learning.model_lab`, the transformer byte-bias hook, the five capability modules, builder wiring and ~70 tests). **That state is not in the delivered artifacts**: neither the repository HEAD (`528db57`) nor the shipped `cognify-py-parity.zip` contains `weight_io.py` / `model_lab.py` or the pack modules — the port was lost with a working copy before it was ever re-zipped or re-pushed. The honest current parity map lives in `docs/DOCUMENTATION.md` §12 (workshop and the coding-agent / data-analytics / security packs: C#-only; music and translation: partial). Re-porting the workshop + packs to CognifyPy is queued as its own round.

29 C# tests: `WeightIOTests` (containers, byte editing, translation, bridge, workshop) + `CapabilityPackTests` (packs, DTW transcription, builder wiring).

## Round 5: IntelliSense-ready API documentation + the transformer defaults parity fix

### Every public member now explains itself
- **~240 XML doc blocks added across 22 files** until the *entire* public and protected surface of `src/Cognify` is documented: classes, interfaces, enums and their members, methods, properties, fields, events, delegates, constructors. Hovering anything in Visual Studio / Rider / VS Code now shows a real summary; parameters carry `<param>` notes with units, ranges and defaults, methods carry `<returns>` where the contract isn't obvious.
- **Enforced by the compiler**: `GenerateDocumentationFile` was already on, but `CS1591` ("missing XML comment") was suppressed — missing summaries could sneak in silently. The suppression is gone; a public member without a summary now fails a warning-clean build. The generated `Cognify.xml` (~650 KB of IntelliSense data) ships next to the DLL.
- Heaviest fills: `TransformerLM` (76 — the training DTOs and caches), `MindSnapshot` (31 — every persisted field), `ChatJinja` (30 — the template engine internals), `JpegCodec` (34 — Huffman/DCT/segment parsing), `DeepNet` (23), plus the event-args and exception constructors, the `Language` and `GgufValueType` enum members and everything else the compiler flagged.

### Transformer defaults: back in lockstep with CognifyPy (and ~50× faster lazy training)
- The C# `TransformerConfig` had drifted from the Python `TransformerConfig`: dim 32 vs 16, heads 4 vs 2, layers 2 vs 1, context 16 vs 12, FFN multiplier 4 vs 2, max windows per epoch 512 vs 96, and the lazy auto-train fired every 600 tokens × 6 epochs vs Python's 800 × 3. Every one of those numbers also lands in training reports and parameter counts, so the two engines were NOT reporting the same thing for identically-built minds.
- The divergence was also a live performance bug: a default-built mind's auto-train pass grew to 25-45 seconds as the observation buffer filled, so `TrainFile` on the 1,127-line `words-and-meanings` corpus effectively hung (the full-suite regression stalled on `TrainingTests.Words_And_Meanings_Corpus_Trains_All_Lines_As_Facts` for 400+ seconds and never finished).
- Defaults now match the Python engine exactly (dim 16, heads 2, layers 1, loop 1, context 12, FFN ×2, batch 16, max windows/epoch 96, auto-train 800 tokens / 3 epochs): the corpus trains in ~26 seconds, every line lands as knowledge (facts = 1,127, sayings = 0 — parity with CognifyPy), and the full 784-test suite runs green in 42 seconds wall clock. CognifyPy's `TransformerConfig` docstring updated to say the C# mirror ships the same numbers.

## Round 6: deep documentation (docs/DOCUMENTATION.md ~786 → 1,004 lines)

The shared reference (`docs/DOCUMENTATION.md`, byte-identical in both repos) was extended from source — every API name, default and file format below verified against the code:

- **Five capability-pack sections** (§5.21–5.25): the coding agent's five-stage pipeline with its audit checks and the honest VERIFY status, data analytics (delimiter sniffing, stats/correlations/regression/outliers), music (five moods, sections, WAV + Type-1 MIDI, per-seed determinism), security (all 11 rule ids listed, password strength, log screening, scoring), translation (phrasebook + coverage, StreamTranslator, DTW speech commands with enrollment). Each section states the Python twin's status explicitly.
- **Web exploration** (§5.18): `ExploreSite` / `ExploreWeb` / search-into-results, `WebExplorationOptions` fluent knobs and clamps, the unified `IWebPageFetcher` stack and the honest bot-UA fallback.
- **Imaging codec table** (§5.13): PNG (all bit depths, Adam7, adaptive filtering), JPEG baseline+progressive read AND export, BMP, GIF, PNM — both twins.
- **Code tooling** (§5.19): TypeScript, compilable C# endpoint scaffold, keyword-safe identifiers, five SQL dialects with per-dialect date/limit/quote rules, the string-aware analyzer and fence parsing.
- **Byte-level tokenization** (§6.5): the fixed 4+256+merges token space, the BPE trainer, `ByteMapper`, snapshot travel, tokenizer files — both twins.
- **Model workshop** (§6.6): `ModelLab` Train/FineTune/Evaluate, feature heads, byte weights, the `cognify-model-lab` checkpoint format (C#-only, stated).
- **Weight I/O** (§8): safetensors/NumPy/GGUF readers with dtype coverage, the `.cogw` container, `ByteWeightTable`, GPT-2/Llama checkpoint translation with the TranslateReport contract, HF ByteLevel tokenizer export.
- **Corrections**: `TransformerConfig` defaults paragraph updated to the round-5 lockstep values (dim 16 / heads 2 / layers 1 / context 12 / FFN ×2 / windows 96 / auto-train 800×3 — the doc still described the pre-fix 32/4/2 defaults); sample report lines marked as examples with the real 2,592-parameter count for a 96-word default model; test counts updated (C# 784 across 51 files, Python 727 across 37 files); project tree gained the five pack directories + `Imaging/`; the round-4 "Python twin parity" claim corrected (see above); §12 now carries the full parity matrix.
- **CognifyPy**: `cognify/__init__.py` version bumped `1.1.0` → `1.2.0` (pyproject already said 1.2.0) and the `TransformerConfig` docstring now states the C# mirror ships the same default numbers (the round-5 docstring edit had also been lost with the working copy).

## Round 7: per-feature guides (docs/guides/ — 33 guides + index)

One guide per feature, written from a fresh file:line-verified source sweep (three parallel code-mapping passes covering the mind kernel/cognition, perception/tools, and learning/export), with every signature, default and threshold taken from code — not from memory:

- **The mind**: 01 Mind & the cognitive cycle (stage order, first-module-wins contract, all nine events), 02 MindBuilder & configuration (every `With*` method, effort ladders 50/100/200/300/400, ceiling clamps, lenient mode).
- **Cognition**: 03 reasoning (fact grammar, verb map, forward chaining, induction, taught arithmetic incl. the wrong-answer rejection rule), 04 thinking (eight styles, deliberation scoring weights, impulse gate, automatic-level chooser), 05 memory (decay/consolidation/flashbulb rules, recall scoring, associative spread), 06 emotions (all 37, appraisal dimensions, mood inertia), 07 goals (drive growth multipliers, urgency formula, tag→action planner), 08 personality & gender (trait modulation formulas, pronoun validation).
- **Learning & models**: 09 learning engines (MicroNet/DeepNet/Adam, the 0.4·Q+0.3·prior+0.3·rewardNet blend, adaptive neural weight 0.25–0.80, replay), 10 self-improvement (implied ±0.65/−0.75, EMA 0.35, retire ≤ −0.45), 11 next-token (trigram stupid backoff 0.4/0.16, hybrid 0.6), 12 Lexicon, 13 TransformerLM (full config table, windowing, Loop mode, generation guards), 14 byte tokenizer (4+256+merges token space, ByteMapper), 15 ModelLab workshop (C#-only), 16 weight I/O & GPT-2/Llama translation (C#-only).
- **Perception**: 17 vision (55-object backend, spatial/color/brightness hints; Py twin reads real pixels), 18 imaging codecs, 19 audio + DSP suite, 20 embeddings (FNV-1a dual-hash scheme, weights 1.0/0.7/0.35), 21 multilingual (14 languages, script verdicts), 22 translation pack (phrasebook coverage honesty, StreamTranslator, DTW speech commands).
- **Action**: 23 tools (the ITool contract, all built-ins incl. the three ManualOnly web tools, the five-step auto-invocation gate), 24 web (search-into-results, ExploreSite, honest bot-UA fallback), 25 code (scaffolds, string-aware analyzer, five SQL dialects, fence parsing), 26 coding agent (C#-only), 27 data analytics (C#-only), 28 music (C#-only pack; Py WAV melodies), 29 security (all 11 rule ids, C#-only), 30 media generation (intent regexes, source–filter speech synthesis, media store).
- **Infrastructure**: 31 export (archive vs runnable GGUF, metadata keys, safetensors sharding, ChatJinja), 32 persistence (the snapshot, 19 SQLite tables, restore semantics), 33 CLI & demos (both demos' slash commands, shipped corpora).

Each guide ends with an explicit Python-twin status and a Gotchas list; the index links from DOCUMENTATION.md's intro. CognifyPy carries the identical set (`docs/guides/`).

## Round 8: full feature parity (C# ↔ CognifyPy)

The user asked for parity both ways. Everything C# had that Python lacked is now ported, and everything Python had that C# lacked is now added — with mirrored tests on both sides.

**Added to Cognify (C#):**
- `Mind.Observe(text)` — the Python twin's `observe()`: runs the full cycle on a plain statement (salience 0.5) without demanding a question.
- `Mind.Stats()` — the Python twin's `stats()`: the mind as a plain dictionary (`name/cycles/facts/memories/goals_open/capabilities/personality/emotions/thinking/expression/learning?`), emotion keys snake_case (`high_spirits`) for twin parity.
- Two new built-in tools ported from Python: **random number** (dice/coin/range, inverted bounds still roll) and **unit convert** (km↔mi, kg↔lb, C↔F via `UnitSniffer`; unknown pairs fail honestly). `BuiltinTools.RegisterAll` now registers five local tools; `ToolModule.ExtractArguments` grew `low/high`/`conversion` cases.

**Ported to CognifyPy (from the C# sources, line-faithful):**
- **Security pack** (`cognify/capabilities/security.py`): all eleven rule ids with their regexes/severities/fixes, the 100 − 18/9/4 score, leet-normalizing password strength, brute-force/repeated-error log screening.
- **Coding agent pack** (`cognify/capabilities/coding_agent.py`): PLAN→DRAFT→AUDIT→REVISE→VERIFY with the string-aware audit rules — and it owns the REAL VERIFY gate (`compile()`), which the C# side already deferred to the twin.
- **Data analytics pack** (`cognify/capabilities/data_analytics.py`): delimiter sniffing, RFC-4180 cells, per-column stats, Pearson, least-squares regression with r², z-score outliers, frequency-keyed summarizer.
- **Translation pack** (`cognify/capabilities/translation.py`): the 16-phrase × ES/FR/DE/ZH phrasebook, 20-entry word dictionary, coverage reporting, `StreamTranslator`, and the DTW `SpeechRecognizer` (energy + ZCR + 8 log-spaced Goertzel bins, energy-VAD, band-constrained DTW, threshold 0.55).
- **Music pack** (`cognify/capabilities/music.py`): five moods, intro/verse/chorus/outro, chord-tone melody + bass + arpeggio, 16-bit 22050 Hz WAV and Type-1 MIDI (chunk headers little-endian byte-for-byte like the C# build — both tests walk them identically).
- **Model workshop** (`cognify/learning/model_lab.py`): `ModelLab`/`FeatureHead`/`FineTuneReport` — train, fine-tune (lr×scale, early stop), feature heads over frozen mean embeddings, byte-weight tables, one-file checkpoints that restore their own architecture.
- **Weight I/O** (`cognify/learning/weight_io.py`): `SafetensorsReader` (F64/F32/F16/BF16/ints/BOOL), `NumpyIo` (.npy v1/v2/v3, C/Fortran, both endiannesses; .npz), `GgufWeights` (F32/F16/Q8_0), byte-addressable `WeightStore` (`.cogw`), `ByteWeightTable`, `ExternalWeightTranslator` (GPT-2/Llama aliases, fused-QKV split, vocab reconciliation), `WeightBridge`.
- Transformer gained `set_byte_weights`/`byte_weights` (byte-level-only, prediction/generation-only bias, persisted in snapshots) and `apply_tensors` (shape-checked write, embedding reconcile, Adam reset) — the two halves the workshop and bridge need.
- Mind conveniences: `mind.see(description, data=…)` / `mind.hear(content, data=…)` (real pixel/waveform analysis when bytes are given, plain-text registration otherwise) and `mind.explore_web(url)` (single-page reader, scheme-less urls).

**Composer parity fix:** a headline capability percept now wins the reply like a C# module response (first-module-wins) — `composer.headline_percept()` counts as a confident answer, and the impulse path yields to it. Previously the style learner could bury a capability's answer under a curious/emotional candidate.

**Wiring:** builder grew `enable_coding_agent/enable_data_analytics/enable_security/enable_translation/enable_music`; `with_all_modules()` now enables all twelve capabilities (matching C# `WithAllModules`); `_HEADLINE_ORDER` gained the five new pack names.

**Tests:** C# 791/791 green (new: Observe/Stats/random/unit-convert, both direct and through the cycle). Python: 25 capability-pack tests + 16 weight/lab tests added (`tests/test_capability_packs.py`, `tests/test_weight_lab.py`), every assertion mirroring its C# counterpart; the pre-existing suite stayed green.

**Unsloth Studio detection round (C# `fa81265`+):** the exported chat
template now carries BOTH Studio trigger strings — `enable_thinking` and
`reasoning_effort` — in the thinking cue (word mode: `effort low<eos>assistant
thought`; byte mode: `effort: low<eos>assistant: thought:`; byte-identical
with no variables; the effort line never appears with
`enable_thinking=false`). The embedded manifest clamps the reasoning
ladder/level into the thinking ladder so Studio's quoted-level scan returns
exactly `EffortLevels(ThinkingCeiling)` for Only1..Only5 (KV keys keep the
true reasoning ceiling). `ChatTemplateGenerator.VerifyExportedTemplate`
self-verifies the effort renders and the off render at export time.
`EffortTrainingLines.Generate()` emits the `effort <level>` ↔
`thought-length` training pairs the cue needs in-vocabulary. New
`scripts/check_unsloth_detection.py` reimplements Studio's scan over any
exported GGUF (gguf-py when installed, built-in parser otherwise) and exits
non-zero on a thinking mind without `enable_thinking_effort` — the pre-fix
Fino GGUF fails it, the re-export passes. C# suite: 799/799 (8 new
detection tests: triggers, scan-per-ceiling with a reasoning-leak attempt,
non-thinking mind, training-line pairing).

**Honest limits:** effort levels change prompt text only (frozen weights, no
runtime thinking loop); the words must be trained in (EffortTrainingLines);
`assistant thought` is plain text, not a `<think>` block; runtime-only
capabilities stay invisible to Studio.

**Think-protocol export round (C# `8d5177f`+):** the dialogue→llama.cpp path
got four root-cause fixes, each found by measuring, not guessing.

1. **Role prefixes in training.** `ObserveDialogue` fragments previously
   encoded the bare user text ("hello"), while the exported template renders
   `user hello<eos>…` — the deployed prompt literally began with a token the
   model had never seen in position. The fragment now carries the `user `
   prefix (mirrored in Python). Found because "user" was absent from an
   arcs-only vocabulary.
2. **Think markers are GGUF specials.** As normal BPE pieces, llama.cpp's
   GPT-2 pre-tokenizer shredded `<think>` into untrained byte fragments
   (ids in the zero-embedding region); the served model produced noise. The
   word-mode export now emits the six word-mode specials (pad/unk/bos/eos/
   think/think-end) as SINGLE pieces — llama.cpp matches specials by exact
   string before the pre-tokenizer — with the trained embedding rows and
   full output-head rows on the think markers.
3. **`</think>` must be NORMAL-typed, not CONTROL.** Measured at the
   thought-close decision: `</think>` was the model's top-1 token (~0.77
   probability) yet never generated — llama.cpp's sampler refuses to emit
   CONTROL tokens. Prompts never contain `</think>` in the think protocol
   (only `<think>`, which stays CONTROL for input matching), so typing the
   close marker NORMAL costs nothing on input and unlocks generation;
   detokenization and the reasoning parser work on the literal text either
   way.
4. **Deterministic thoughts + guaranteed think-open window.** The cycled
   thought pool made every phrase transition ambiguous (sometimes another
   phrase, sometimes the close marker) — the model read that as "keep
   talking" and never closed. Effort thoughts are now the FIRST (i+1) pool
   phrases in fixed order (pool phrases shortened to 4 words), and
   `ComputeArcBoundaries` also guarantees the think-open boundary
   (`<think>` → the thought's first word) a full-length window each epoch,
   while user-less think-close windows (arcs longer than the context, which
   teach the answer marginally and drown the discriminating signal) are
   skipped.

Also fixed: `Score()` crashed scoring the first token of a text (empty
window → `logits[-1]`); scoring now starts at the second token, matching the
evaluator's pair semantics. The two previously-skipped dialogue-arc tests are
un-skipped and pass; **C# suite 807/807 green**. The Python mirror carries
every change (`cognify/learning/transformer.py`,
`cognify/core/effort_training.py`, `cognify/export/exporter.py`).

**Honest limits:** the exported model still needs enough training epochs for
the bridge to beat the marginal answers (the arc tests needed ~150 at Dim
32/Layers 2; the workshop now trains a fixed 150-epoch budget with boundary
copies 3 — prose held-out validation stalls long before the dialogue
protocol converges, and restore-best on prose-only would roll back to a
pre-arc epoch, so the export workshop deliberately trains fixed-budget and
reports the curve; early stopping itself stays a library feature,
validation-split + patience + restore-best, covered by ChatTrainingTests).
