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
