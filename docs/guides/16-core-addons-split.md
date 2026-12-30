# 16. The core/addons split — `Cognify.Extension.Addons`

Round 32. Cognify is now two assemblies/packages: **core Cognify** (the
majors) and an **optional addons** layer. The majors — thinking,
reasoning, transformers/learning (incl. the loop transformer and depth
distillation), cognitive levels/capabilities, memory, emotions, goals,
persistence, export, compose, tool use, the Mind/Builder/Modifier
cores — never import the addons. Everything micro and optional (coin
flipper, dice roller, magic oracle, random picker, calculator, clock,
random number, text stats, unit convert + the four party-trick tools)
moved OUT of core into `Cognify.Extension.Addons` (C#) /
`cognify_addons` (python). `cognify.extras` and `Cognify.Extras` are
gone.

## What stayed in core: the contract

Core ships `cognify/core/addons.py` / `Cognify/Core/Addons.cs`:

- `MicroModule` — the base every optional module implements
  (describe first, attach returns an honest report);
- `ExtraModules` — the container every Mind carries
  (`mind.extra_modules` / `mind.ExtraModules`), now registry-driven;
- `AddonFactories` (C#) / `ADDON_FACTORIES` (python) — the
  name→factory registry plus the five BUILTIN addon names (calculator,
  clock, random_number, text_stats, unit_convert) whose implementations
  core wires but does not own.

## How the optional side plugs in

- **python**: `import cognify_addons` — module import registers all 9
  factories into the core registry (or call `cognify_addons.register_all()`).
- **C#**: reference the `Cognify.Extension.Addons` project — a
  `[ModuleInitializer]` registers all 9 factories automatically when
  the assembly loads. The round-30 chainable `WithCoinFlipper()` sugar
  is back as extension methods on `ExtraModules`.

## Honest when absent

Without addons, core works standalone: `with_addon("x")` raises
`AddonNotFoundError` / `ArgumentException` whose message lists the
registered addons or says "install cognify_addons" / "reference
Cognify.Extension.Addons"; `builtin_tools()` assembles to an empty
list; the modifier's named routing reports `addon not registered`
instead of attaching anything. A fresh interpreter/subprocess test
asserts exactly this: 0 registered addons → 9 after import.

## Tests

9 python + 7 C# round-32 tests: the old namespaces/packages are gone,
the contract lives in core, standalone honesty (registry empty, empty
builtin toolset, honest modifier), registration on import/reference,
idempotent attach via `with_addon` and the sugar, save/load skipping
unknown saved names, and alias building (`coin` → `coin_flipper`).
