# Guide 10 — Generalized coding (round 27, C#)

Cross-language code generation from exact templates, plus language
detection and translation. No cloud, no guessing — templates are exact.

## Enable it

```csharp
using Cognify.Core;

var mind = MindBuilder.Create("polyglot").WithGeneralizedCoding().Build();
// or: mind.Modify().AddModule(new GeneralizedCodingModule()).Apply();
```

## Generate a task in six languages

```csharp
using Cognify.Extensions;

Console.WriteLine(GeneralizedCodingModule.Generate("dedupe", "python"));
// list(dict.fromkeys(items))
Console.WriteLine(GeneralizedCodingModule.Generate("dedupe", "javascript"));
// [...new Set(items)]
Console.WriteLine(GeneralizedCodingModule.Generate("dedupe", "csharp"));
// items.Distinct().ToList()
Console.WriteLine(GeneralizedCodingModule.Generate("reverse_string", "rust"));

foreach (var lang in GeneralizedCodingModule.Langs)
    _ = GeneralizedCodingModule.Generate("sum_list", lang);
```

Tasks: `dedupe, reverse_string, flatten, chunk, word_count, sum_list,
max_list, unique_words`. Languages: python, javascript, typescript,
csharp, go, rust (typescript renders the javascript body with a
type-annotation note).

## Detect + translate

```csharp
GeneralizedCodingModule.DetectLanguage("using System; Console.WriteLine(1);"); // csharp
GeneralizedCodingModule.DetectLanguage("package main\nfunc main() {}");        // go
GeneralizedCodingModule.DetectLanguage("def add(a, b):\n    return a + b");    // python

GeneralizedCodingModule.Translate("items = dedupe(items)", "rust"); // task → rust code
```

## Through the cognitive cycle

With `WithGeneralizedCoding()` enabled, "write a dedupe function in go"
in a stimulus produces the exact go code in the response draft and
`context.Bag["generalized_coding.language"]`.

## Extend

Add a template row per language in the module's `Templates` table; the
python twin (`GeneralizedCodingCapability`) mirrors it — keep both in
sync when you add tasks or languages.
