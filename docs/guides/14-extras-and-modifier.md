# 14. ExtraModules and the MindBuilder-style MindModifier

Round 30. Two changes with one idea behind them: the same fluent,
honest surface everywhere.

## ExtraModules — the micro modules

Micro features (a coin flipper, a dice roller, an oracle, a picker)
now live in their own registry that every Mind carries, attached with
one call:

```csharp
mind.ExtraModules.WithCoinFlipper();   // C#
```
```python
mind.extra_modules.with_coin_flipper()  # python
```

Nine micro modules ship: `coin_flipper`, `dice_roller`,
`magic_oracle`, `random_picker`, plus the five default mind-tools —
`calculator`, `clock`, `random_number`, `text_stats`, `unit_convert` —
whose implementations MOVED here from the tool layer (verbatim; the
builder's builtin toolset re-assembles them from the extras, so
`tool_use` wiring is unchanged). Attach is idempotent, describe()
lists what is attached, and the names persist through save/load
(python `to_dict`, C# MindSnapshot). When a mind has no tool module,
micro tools land in `ExtraModules.LocalRegistry` instead of vanishing.

Anything major stays where it is: reasoning, memory, emotions,
transformer, senses, modelmod — untouched.

## MindModifier, rebuilt like MindBuilder

The modifier now mirrors the builder's shape: a KNOWN list
(`KNOWN_MODIFICATIONS` / `MOD_ALIASES`), with_* chainables, a plan
you can read before applying, and a terminal that returns the mind:

```python
mind.modify().with_trait("openness", 0.9) \
    .with_knowledge(["the moon reflects sunlight"]) \
    .with_extra_module("coin_flipper").build()   # returns the mind
```

```csharp
mind.Modify().WithKnowledge(new[] { "..." })
    .WithExtraModule("coin_flipper").Build();
```

`build()` applies the whole plan and returns the mind (MindBuilder
parity); `apply()` still returns report lines. The old names
(`set_trait`, `teach`, `forget`, `add_capability`, …) remain as
aliases, so every earlier caller keeps working. `with_extra_module`
bridges the two halves: the modifier can queue micro-module
attachments just like traits and knowledge.

## Tests

17 python tests and 11 C# tests cover: the user's example call
literally, tool registration under both registries, the moved tools'
unchanged behavior (`2 + 2 = 4`, unit conversions, char counts),
idempotent attach, describe-before-apply, save/load roundtrip of
attached names, and the modifier chain ending in `build()`.
