# 13. ModelModifier — llama.cpp / huggingface surgery

Round 29. The MindModifier now reaches past the mind itself and into
the model files: ONE `.safetensors` single file, or a llama.cpp GGUF
converted into one. 14 modules, numpy-only on the python side
(no torch / safetensors / gguf packages needed — both formats are
implemented from spec), byte-exact on the C# side. Everything runs
offline and locally, like the rest of the fork.

## The contract

Every module follows the house rules: `describe()` explains the plan
before anything happens, `apply()` returns an honest report line, and
state-changing modules say exactly what they touched. Inspect modules
(`tensor-stats`, `verify`) never modify. Failed edits are reported,
never silently skipped.

## The single-file rule

One in, one out: the modifier opens ONE model file (auto-detected —
`.safetensors` starts with `{"`, GGUF starts with the `GGUF` magic),
applies the module chain, and writes ONE modified `.safetensors` file
with `modified_by: Cognify ModelModifier` in its metadata. GGUF inputs
are converted first (dequantizing F32/F16/BF16/I8/Q8_0 and renaming
`blk.N.*` to huggingface names), so a llama.cpp model behaves like any
HF single-file checkpoint once inside.

## The modules

| module | what it does | honesty note |
| --- | --- | --- |
| `tensor-stats` | dtypes, shapes, param count, per-tensor RMS | read-only |
| `verify` | header/offset consistency + content hash | read-only |
| `dtype-cast` | F32 → F16/BF16 for size | reports the payload delta |
| `int8-quantize` | per-tensor absmax int8 + F32 `<name>.scale` | dequantize = `tensor * scale` |
| `layer-pruner` | drop `blk.N.` / `model.layers.N.` families | config untouched — stated |
| `head-prune` | zero head rows in q/k projections | masked, not retrained |
| `embedding-edit` | edit one token row / mean-pad vocab resize | row-exact |
| `norm-boost` | scale norm weights, clamped 0.5..2.0 | band stated |
| `surgical-tensor-edit` | scale/add/clamp ONE named tensor | loud no-op if absent |
| `merge-files` | weighted average of two+ single files | only-in-one names listed |
| `delta-patch` | base + delta = patched single file | mismatches listed |
| `lora-pack` | (trained − base) packed as one delta file | feeds `delta-patch` |
| `gguf-convert` | GGUF → single .safetensors | name mapping logged |
| `gguf-metadata` | read/edit GGUF KV metadata | edits go to a copy |

## Usage

Python:

```python
from cognify.modelmod import ModelModifier, DtypeCastMod, Int8QuantizeMod

mm = ModelModifier.on("fino-llamacpp.gguf")     # auto-detects GGUF
mm.use(DtypeCastMod("F16")).use(Int8QuantizeMod())
print(mm.describe())                             # the plan, before applying
for line in mm.run():                            # honest reports
    print(line)
print(mm.commit("model.modified.safetensors"))   # ONE output file
```

Through the mind-level MindModifier:

```python
mind.modify().modify_model(
    "model.safetensors", out_path="model.new.safetensors",
    build=lambda m: m.use(DtypeCastMod("F16"))).apply()
```

C#:

```csharp
var mm = ModelModifier.On("fino-llamacpp.gguf");
mm.Use(new DtypeCastModule("F16")).Use(new Int8QuantizeModule());
Console.WriteLine(mm.Describe());
mm.Run();
Console.WriteLine(mm.Commit("model.modified.safetensors"));
// or through the mind:
mind.RunModelSurgery("model.safetensors", "model.new.safetensors",
    mm => mm.Use(new DtypeCastModule("F16")));
```

## What the tests prove

24 python tests (`tests/test_round29_modelmod.py`) and 19 C# tests
(`Round29ModelModTests.cs`): safetensors byte-roundtrip and 8-aligned
header layout; BF16/F16 precision windows; int8 quantize→dequantize
within half a quantization step; head-prune zeroing exactly the chosen
rows; vocab resize row counts; merge/delta/lora-pack roundtrips; and
the REAL uploaded model — `upload/fino-llamacpp.gguf` is read live in
the tests, its metadata parsed, tensors dequantized, and converted into
a valid single `.safetensors` file.

## Limits, stated plainly

Quantization here is storage-grade (per-tensor absmax), not
per-block-searched like llama.cpp's `Q8_0` runtime path — write-side
Q8_0 uses the same 32-value block layout so llama.cpp can read the
output. No GPU, no training, no inference: modules reshape numbers in
files, they do not improve a model's mind. Read-side GGUF support
covers F32/F16/BF16/I8/Q8_0; the K-quants (Q4_K etc.) are reported as
unsupported rather than misread.
