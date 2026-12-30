# 17. The MindBuilder module split — optional capabilities in Addons

Round 33, python parity of the C# split. The MindBuilder surface is
UNCHANGED — `enable_code()`/`with_code()` (C#) still exist in core and
still accept the same capability names — but the module IMPLEMENTATIONS
for the optional capabilities moved into `cognify_addons` /
`Cognify.Extension.Addons`:

    code, coding_agent, embeddings, multilingual, human_skills,
    geometry, generalized_coding, coding_rl  (+ C#: data_analytics,
    music, security, translation, addons4 catalog, model_mod surgery)

Core keeps: thinking, reasoning, learning/transformers, memory,
emotions, goals, personality, vision, audio, tool use, media
generation, persistence, export, compose, the fleet runner — and the
builder's flag setters + capability-name validation.

## How it wires

- `import cognify_addons` (or referencing the addons assembly in C#)
  registers the capability factories into the core registry
  (`cognify.core.addons.MODULE_FACTORIES` / `Cognify.Core.AddonFactories`).
- The builder builds enabled capabilities from the registry. Without
  the addons package, enabled-but-missing capabilities get an honest
  `MissingCapability` / `MissingCapabilityModule` whose name is
  `"<cap> (addon missing)"` and whose describe() says where the module
  lives — the mind still builds and explains itself.
- Core code (snapshots, self-description) reaches the embeddings
  capability through the CORE interface `ISemanticMemory` — never by
  naming an addon type. `mind.SemanticMemory`/`CodeEngine`/`Skills`
  (C#) became extension methods in the addons assembly, same names,
  called with parentheses.
- `DetectLanguage` / `SemanticSimilarity` (C#) are now extension
  methods too; python duck-types the same lookups.
