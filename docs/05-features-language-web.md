# 05 — Language, embeddings, web and export in depth

The language-adjacent feature families and the full export pipeline.

## Multilingual & translation (`enable_multilingual()`)

`MultilingualCapability` detects language per stimulus and adapts reply
language; the translation path handles phrase-level translation through
the learned language models (no cloud calls — it works from what the
mind has absorbed, which is why multilingual corpora in `train_file`
directly improve it). **Pairing:** multilingual + manners' per-culture
thanks norms for register-correct replies (08-P1).

## Embeddings (`enable_embeddings()`)

`EmbeddingService` with configurable dimensions
(`with_encoder_dims(n)`) — the mind's `encoder` turns text into vectors
for associative memory similarity, embedding_distance between
TransformerLM words, and clustering-style tools. Pure-local, seeded,
deterministic. **Pairing:** embeddings + theory_of_mind's knowledge
state — nearest-neighbor over known topics decides "build on it" vs
"new territory" (08-P4).

## Tool use (`enable_tool_use()`)

`ToolUseCapability` wraps a `ToolRegistry`: register plain Python
functions with `with_tools(...)` / the registry's `register(fn)` and the
mind can call them in the tools phase when its reply needs external
action. Built-ins are included by default
(`enable_tool_use(include_builtins=...)`). **Pairing:** tool_use +
collaboration's turn maps for multi-actor workflows (08-P6).

## Web search & fetch (opt-in)

`with_web_search()` enables `mind.search_web(query)` (backend selectable
via `with_web_search(...)` options; `allow_web_search` gates it),
`with_auto_web_fetch()` + `mind.explore_url(url)` fetches and absorbs
pages, `with_auto_web_fetch` + `explore_max_pages(n)` caps depth. Results
become percepts + memories, so web knowledge compounds with local
training. **Pairing:** web + train_file — fetch, absorb, then fine-tune
on the absorbed text (08-P6).

## Conversational templates

`mind.apply_chat_template(...)` / `mind.generate_chat_template(...)`
produce and consume chat-format text — the same template family the GGUF
export embeds (`cognify_chat_template`, `generate_chat_template` in the
exporter), so what you test locally is what llama.cpp will serve.

## Export pipeline (all real, all offline)

| Function | Produces |
| --- | --- |
| `export_gguf_llama_cpp(mind, path, options)` | runnable **gpt2-arch GGUF** for llama.cpp / llama-cpp-python / Unsloth |
| `build_gguf(mind, options)` | spec-compliant **GGUF v3** in the custom `cognify` architecture (full weight archive) |
| safetensors sharding | `safetensors_split` in `ExportOptions` shards weights (`shard_filename` / `index_filename`) |
| tokenizer artifacts | byte tokenizer + BPE merges (`byte_encode`, `build_bpe_merges`) |
| `read_gguf(path)` / `diagnose_gguf(path)` | inspect + sanity-check any GGUF |

`ExportOptions` fields that matter most:
`model_name`, `description`, `context_length` / `llamacpp_context_length`,
`vocab_size`, `tokenizer_file`, `quantization_type`, `batch_size`,
`learning_rate`, `epochs`, `save_every`, `safetensors_split`.
The training knobs are embedded as GGUF metadata so external fine-tuning
tools inherit coherent settings (chapter 02 §3.4).

`LlamaCppGgufResult` reports `path, tensor_count, vocab_size, dim, heads,
layers, context_length, feed_forward_length, file_length` — a checksum of
what you exported vs what you configured.

## Serving the mind itself (no export)

`SqliteMindStore` (`cognify/persistence/store.py`) saves the whole mind —
weights, memory, KB, goals, personality — and loads it back fully
continuable. This is the deployment path when you want the mind to keep
learning in production:

```python
from cognify.persistence.store import SqliteMindStore

store = SqliteMindStore("prod.db")
store.save(mind, "scribe")
later = store.load("scribe")     # keeps training where it left off
```
