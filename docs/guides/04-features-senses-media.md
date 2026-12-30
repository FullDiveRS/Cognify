# Guide 04 — Senses and media, practically (C#)

Companion to [docs/04-features-senses-media.md](../04-features-senses-media.md).

## Vision

```csharp
using Cognify.Core;

var mind = MindBuilder.Create("seer").WithVision().Build();
var percept = mind.See("photo.jpg");        // dimensions, palette, objects
var video  = mind.LookAtVideo("clip.mp4");
```

## Audio

```csharp
var mind = MindBuilder.Create("ear").WithAudio().Build();
var heard = mind.Hear("clip.wav");
var edited = mind.EditAudio(heard, ...);
var sources = mind.SeparateAudio(heard);
Console.WriteLine(mind.DescribeVoice(heard));
```

## Media generation (specs, offline)

`WithMediaGeneration()` + `WithMusic()` produce structured, saveable,
deterministic specs; a real generator backend plugs into the same
interface (docs/04 has the pipeline).

## GIF + JPEG codecs are real

The imaging codecs encode/decode JPEG and GIF (with a working GIF
encoder) — render story arcs frame by frame into animations.

## Plug in your own module

```csharp
using Cognify.Core;

var mind = MindBuilder.Create("d")
    .WithModule(new DiaryModule())          // your CognitiveModuleBase subclass
    .Build();
```

Subclass `CognitiveModuleBase`, decide what stimuli you handle, return
percepts — the mind calls you every cycle. Or attach later:
`mind.Modify().AddModule(new DiaryModule()).Apply()`.
