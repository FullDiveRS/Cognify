# 19. MindModifier in Main — two modify options + mindbuilder tool calling

Round 35. MindModifier (and the model-surgery machinery it drives) is
back in the Main project as part of Core — and it now offers TWO modify
options, callable both from code and BY the model itself.

## The move

- C#: `ModelMod/` (`ModelModifier`, `ModelIo` — `Tensor`, `SafeTensorFile`,
  `GgufFile`, `NameMap`) moved from `Cognify.Extension.Addons` into
  `src/Cognify/ModelMod/` — namespaces unchanged, addons keep compiling.
- python: `cognify/modification.py` moved into the core package as
  `cognify/core/modification.py` (imports `..modelmod`,
  `..capabilities.base`, `..learning.distillation`).

## Option 1 — modify a MindBuilder-built mind

```csharp
mind.Modify().WithTrait("openness", 0.9).WithGoal("stay curious").Apply();
```

```python
mind.modify().with_trait("openness", 0.9).with_goal("stay curious").apply()
```

## Option 2 — modify an existing .gguf model file

```csharp
var saved = MindModifier.ForGguf("model.gguf")
    .ScaleNorms(1.5, "norm").QuantizeInt8("q_proj")
    .BuildToFile();
```

```python
MindModifier.for_gguf("model.gguf").scale_norms(1.5, "norm") \
    .quantize_int8("q_proj").build()
```

`describe()` shows the tensor-surgery plan; `apply()` runs it and saves
ONE modified model file (gguf input, safetensors output — the round-29
honest single-file contract; tensor names map to HF style on load).
`MindModifier.BindGguf(path)` lets both options run in one plan.

## mindbuilder tool calling — the model uses it itself

The `mindbuilder` tool is registered on the mind (python: whenever
`tool_use` is enabled; C#: an `ITool` riding the existing
`Cognify.Tools` registry). The model can call:

- `trait <name> <value>` / `teach <fact>` / `forget <pattern>` /
  `goal <text>` — option 1 on itself,
- `gguf scale <pattern> <factor>` / `gguf quantize <pattern>` /
  `gguf cast <dtype>` — option 2 on the file bound via
  `MindBuilder.WithGgufModel(path)` / `builder.with_gguf_model(path)`.

Explicit `@mindbuilder(...)` calls win outright; modification-shaped
asks nothing else answered run the tool implicitly; every report is
honest ("no .gguf model bound — call WithGgufModel first").

## Also fixed

`cognify/modelmod/io.py` crashed saving int8 tensors under numpy>=2
(scalar `.newbyteorder` is not callable) — now wraps in `np.dtype(...)`
first. C# goal edits require the goals capability (`.WithGoals()`).
