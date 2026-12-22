# 02 — Model training bible: from scratch, existing models, fine-tuning

This is the complete, in-depth guide to Cognify models. Everything here
runs against the real code (`CognifyPy/cognify/`); every snippet in this
chapter is executed by `scripts/verify_doc_examples.py` before shipping.

Three paths, one pipeline:

1. **From scratch** — build a mind, configure its transformer, feed it a
   corpus, deep-train, validate, export.
2. **Existing models** — resume a saved mind from the SQLite store,
   inspect any GGUF with `read_gguf`, serve the exported model in
   llama.cpp / Unsloth.
3. **Fine-tuning** — continued training on an already-trained mind: full
   knob control (`TransformerTrainOptions`), validation-split regression
   checks, tokenizer growth, and the external Unsloth/llama.cpp loop.

## 2.1 From scratch — the whole path

### Step 1: decide the architecture

The transformer is configured through the builder hook:

```python
from cognify import MindBuilder

def arch(c):
    c.dim = 96          # embedding width
    c.heads = 4         # attention heads
    c.layers = 3        # transformer blocks
    c.loop = 1          # set 2 for weight-tied recurrent depth
    c.context_len = 64
    c.learning_rate = 0.02
    c.max_vocab = 4096
    return c

mind = MindBuilder("scribe").with_seed(7).with_transformer(arch).build()
```

What each knob does (all real `TransformerConfig` fields):

| Field | Meaning |
| --- | --- |
| `dim` | embedding width — model capacity per token |
| `heads` | attention heads per block |
| `layers` | transformer blocks |
| `loop` | **weight-tied recurrent depth** — `loop=2` runs one block stack twice per pass (more thinking per token, no more parameters) |
| `context_len` | tokens of context per training window / generation |
| `ffn_mult` | FFN hidden width multiplier |
| `dropout` | regularization during training |
| `learning_rate` | default rate; `TransformerTrainOptions` can override per run |
| `seed` | weight init + window shuffle RNG |
| `max_vocab` | ceiling for the learned vocabulary |
| `batch_size` | windows per optimizer step |
| `max_windows_per_epoch` | cap on windows sampled per epoch |
| `grad_clip` | gradient clipping bound |
| `tokenizer` | word-level tokenizer (grows via `ensure_word`) |
| `byte_tokenizer` | byte-level fallback, trainable with BPE merges |

### Step 2: give the mind a corpus

Two layers of learning happen from text:

- `mind.train(text)` / `mind.train_all(lines)` — instant learning: facts
  ("birds are animals") land in the KB, counting lines teach the number
  line, plain conversational lines become *sayings* (the sentence shapes
  the mind can speak), and every line feeds both language models.
- `mind.observe(text)` — conversational observation without explicit
  training semantics.

Corpus files: one utterance per line; blank lines and `#` comments are
ignored:

```
# corpus.txt — one utterance per line
birds are animals that have feathers
2 + 2 = 4
hello, how can I help you today?
the sun rises in the east
```

### Step 3: train — the two passes

```python
report = mind.train_file("corpus.txt", validation_split=0.2, split_seed=42)
print(report.lines, report.facts_learned, report.sayings_added)

deep = mind.train_deep_model(8)          # or a TransformerTrainOptions(...)
print(deep.initial_loss, "->", deep.final_loss, "| epochs:", deep.epochs)
```

`train_file` is the *knowledge + vocabulary* pass; `train_deep_model` is
the *gradient descent* pass over the transformer on everything observed.
The `TransformerTrainingReport` carries `epochs`, `windows`,
`initial_loss`, `final_loss`, `parameters`, `vocabulary`, `duration`,
`learning_rates`, `per_epoch_losses` and `stopped_early` — the last two
matter for fine-tuning diagnostics.

### Step 4: validate honestly

`validation_split=0.2` holds 20% of the file OUT of training and scores
it under the trained transformer: `report.validation_loss` is
cross-entropy in nats/token on held-out lines — the generalization check
a re-train loop cannot give you. Rule of thumb: if validation loss is
much higher than training loss, the model is memorizing; add data or
reduce capacity.

### Step 5: export

```python
from cognify.export.exporter import export_gguf_llama_cpp, ExportOptions

res = export_gguf_llama_cpp(mind, "scribe-llamacpp.gguf", ExportOptions(
    model_name="scribe", description="first from-scratch mind",
    context_length=64))
print(res.tensor_count, res.vocab_size, res.dim, res.layers, res.file_length)
```

This writes a **runnable gpt2-architecture GGUF** — llama.cpp,
llama-cpp-python and Unsloth load and generate from it directly. The
cognify-architecture archive (`build_gguf`) and safetensors shards are
covered in chapter 05.

## 2.2 Existing models — resuming and inspecting

### Resume a saved mind (SQLite persistence)

```python
from cognify.persistence.store import SqliteMindStore

store = SqliteMindStore("cognify_minds.db")
store.save(mind, "scribe")               # weights, memory, KB, goals...
same_mind = store.load("scribe")          # fully usable, continues training
print([row["name"] for row in store.list()])
```

`save/load` round-trips the whole mind (`to_dict`/`from_dict`) —
training state included, so "existing model" here means a *continuable*
model, not a frozen artifact. (The demo `demo_minds.db` in the repo root
is the same store.)

### Inspect any GGUF (yours or downloaded)

```python
from cognify.export.exporter import read_gguf, diagnose_gguf

gg = read_gguf("scribe-llamacpp.gguf")
diagnose_gguf("scribe-llamacpp.gguf")     # sanity: magic, tensors, metadata
```

### Serve an exported model externally

The `-llamacpp.gguf` file runs anywhere gpt2-arch GGUFs run:

```
llama-cli -m scribe-llamacpp.gguf -p "hello"
# python: llama-cpp-python / Unsloth also load it directly
```

Chapter 05 documents the chat-template and sampling metadata that make
this work (`cognify_chat_template`, `generate_chat_template`,
`sampling_for`).

## 2.3 Fine-tuning, in depth

Fine-tuning in Cognify is **continued training of an already-trained
mind**, plus the export→external-finetune loop. Both are covered.

### 3.1 The full knob set: TransformerTrainOptions

```python
from cognify.learning.transformer import TransformerTrainOptions

report = mind.train_deep_model(TransformerTrainOptions(
    epochs=40,
    learning_rate=0.005,   # lower than the from-scratch rate
    decay=0.95,            # lr *= 0.95 after each epoch
    min_delta=1e-4,        # an epoch counts as progress only above this
    patience=4,            # stagnant epochs before early stop
    progress=lambda e, total, loss: print(f"epoch {e}/{total}: {loss:.4f}"),
))
print(report.per_epoch_losses[-5:], "early:", report.stopped_early)
```

Knob semantics (real fields):

- `learning_rate=None` keeps the config's rate — set it lower for
  fine-tuning to avoid catastrophic forgetting of the first pass.
- `decay` multiplies the LR after each epoch; 0.90–0.97 is the useful band.
- `min_delta` + `patience` implement early stopping on stalled loss —
  `stopped_early` in the report tells you it fired.
- `progress` gets `(epoch, planned_epochs, loss)` — wire it to your logs.
- The report's `learning_rates` + `per_epoch_losses` let you plot the
  whole run afterwards.

### 3.2 A fine-tuning recipe that respects the two-model design

The statistical model updates *instantly* on every train line, while the
transformer updates only on deep-training passes. When fine-tuning on new
data, sequence it deliberately:

1. `mind.train_file("new_domain.txt", validation_split=0.15)` — knowledge,
   sayings and vocabulary absorb the new domain; validation loss is your
   baseline-before-deep-pass.
2. `mind.train_deep_model(TransformerTrainOptions(epochs=30,
   learning_rate=0.003, decay=0.95, patience=4))` — move the transformer
   gently toward the new distribution.
3. Regression check: re-run `train_file`'s validation on the ORIGINAL
   corpus (held-out lines) and compare `validation_loss` to the
   from-scratch value. If it degraded badly, mix original data into the
   fine-tune corpus and retry — mixing beats unlearning.
4. `mind.score_fluency("a candidate sentence")` — quick A/B of blended
   fluency before and after.

### 3.3 Tokenizer growth during fine-tuning

New domains bring new words. The word tokenizer grows explicitly
(`TransformerLM.ensure_word`), and byte-level BPE merges can be rebuilt
from the new corpus (`build_bpe_merges` in the exporter). Keep an eye on
`report.vocabulary` across runs: growth is good, runaway growth with a
fixed `max_vocab` is not.

### 3.4 External fine-tuning via the exported GGUF

`export_gguf_llama_cpp` embeds training metadata (`learning_rate`,
`epochs`, `save_every`, `batch_size`, `quantization_type` in
`ExportOptions`) so external tools can pick the run up coherently. The
exported file is a stock gpt2-architecture GGUF, so the full external
loop works:

```
export with Cognify  →  fine-tune in Unsloth / llama.cpp finetune
                      →  bring the improved GGUF back for serving
inspect it anytime with read_gguf / diagnose_gguf
```

### 3.5 When to retrain vs fine-tune

| Situation | Move |
| --- | --- |
| New facts/sayings, same language | `train` / `train_file` only (instant layer) |
| Same domain, more data | `train_file` + one moderate deep pass |
| New domain | mixed-corpus fine-tune (recipe 3.2) |
| Behavior regression after tuning | lower `learning_rate`, raise `patience`, mix original data |
| Architecture change (`dim`/`layers`/`loop`) | from-scratch retrain — weights don't transfer |

## 2.4 The small nets (DeepNet, MicroNet)

Besides the transformer, the learning capability ships two compact
networks for classification/regression tasks: `MicroNet`
(`train_step`, `train`) and `DeepNet` (`train`, `train_classes`,
`from_dict`). Use them for structured tabular-ish problems (sentiment
features, toy controllers) where the transformer is overkill; they are
part of `tests/test_deep_learning.py` and serialize via
`from_dict(state)`.
