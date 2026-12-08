# 16 — Weight I/O & translation — C#

> **C#:** `src/Cognify/Learning/WeightIO.cs` · **Python:** not ported (GGUF *reading* exists: `cognify/export/gguf.py` `read_gguf` / diagnostics) · **Tests:** `WeightIOTests`

## What it is

The reading-and-editing complement to the exporters ([31 — Export](31-export.md)): load foreign checkpoints (safetensors, NumPy, GGUF), inspect and edit weights down to the **single byte**, translate GPT-2/Llama tensors into a live Cognify transformer, and round-trip models through a compact `.cogw` container. **C#-only.**

## Readers

| Source | Reader | Coverage |
|---|---|---|
| safetensors | `SafetensorsReader.Load(byte[])` | F64/F32/F16/**BF16 (widens to F32)**/I64/I32/I16/I8/U8/BOOL |
| NumPy | `NumpyIo` | `.npy` v1/v2 headers, C **or Fortran** order, little/big endian, float16/32/64 + int/uint/bool codes; `.npz` zip archives; writes float32 `.npy`/`.npz` |
| GGUF | `GgufWeights.Load(byte[])` | F32, F16, **Q8_0 (block-dequantized)**; other quants throw honestly (the path-based `Cognify.Export.GgufReader` remains the export-diagnostics reader) |

Everything lands in `WeightTensor(name, shape, double[] data)`.

## WeightStore — byte-addressable weights

Every tensor lives in one little-endian float32 buffer. Per weight: `Set(name, flatIndex, value)` / `AddWeight(…, delta)`. Per **raw byte**: `GetByte`/`SetByte` — bytes `4i..4i+3` belong to weight *i*, so one byte patch rewires the mantissa of one weight. `ToBytes()`/`FromBytes()` serialize the whole store to the **`.cogw`** binary (magic `COGW`, version 1, per-tensor name + shape + raw float32); `Summary()` renders an inventory. The companion `ByteWeightTable` holds one modifiable weight per byte value 0–255 (`Assign`/`Add`/`Get`/`Scale`/`Zero`, JSON round-trip) and feeds `TransformerLM.SetByteWeights` — the per-byte inference bias used by the workshop ([15](15-model-workshop.md)).

## External checkpoint translation

`ExternalWeightTranslator.Translate(model, tensors, sourceFormat)` walks foreign tensors into a live `TransformerLM`:

- **GPT-2 and Llama name aliases** — `transformer.wte.weight` / `model.embed_tokens.weight` → the embedding; `h.N.attn.c_attn` / `layers.N.self_attn.q_proj`-family → block tensors; `ln_f.*` / `model.norm.weight` → the final norm.
- **Orientation fixes** — GPT-2 `Conv1D` `[in, out]` tensors are transposed; the fused QKV `attn.c_attn.weight` `[d, 3d]` splits into `wq`/`wk`/`wv` (bias in thirds).
- **Vocabulary reconciliation** — embedding rows padded with small N(0, 0.02) noise or truncated to the model's vocab; `TransformerLM.ApplyTensors` performs the shape-checked write and resets Adam on success.
- **Never guesses** — unrecognized names are skipped and reported: `TranslateReport` carries `Matched`, `PaddedRows`, `TruncatedRows`, `ResizedDims`, `Skipped`, `Notes` and `Summary()`.

`WeightBridge.ModelToWeightStore(model)` / `ApplyWeightStore(model, store)` round-trip a live model through a store (the same path `ModelLab.Weights()`/`ApplyWeights` use).

```csharp
var tensors = new SafetensorsReader().Load(File.ReadAllBytes("checkpoint.safetensors"));
var report = ExternalWeightTranslator.Translate(model, tensors, "safetensors");
Console.WriteLine(report.Summary());   // "matched 198 tensor(s), padded 0, truncated 0, skipped 4: ..."

var store = WeightBridge.ModelToWeightStore(model);
store.Set("cognify.transformer.wte", 0, 0.0125);   // or store.SetByte(name, byteIndex, value)
WeightBridge.ApplyWeightStore(model, store);
```

## Python twin

**Workshop/weight layer not ported.** Python reads GGUF (`read_gguf`, `diagnose_gguf`) and writes safetensors/GGUF, but has no `WeightStore`, no `.cogw`, no `ByteWeightTable`, no checkpoint translation — confirmed absent from `cognify/`.

## Gotchas

- Translation matches *this build's* transformer layout — an unrecognized name is a report line, never a silent write.
- Q8_0 dequantizes to F32 in memory; re-exporting loses the original quantization.
- Byte edits are raw float32 surgery: bytes 4i..4i+3 are little-endian mantissa-first.
