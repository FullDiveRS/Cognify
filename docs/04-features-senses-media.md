# 04 — Senses and media in depth (C# edition)

Everything the mind can perceive and produce beyond text. All names are
real types under `src/Cognify/` (Senses/, Perception/, Generation/,
Imaging/, Music/, Audio/).

## Vision (`WithVision()`)

Perceives images and video: `mind.See(...)`, `mind.LookAtImage(...)`,
`mind.LookAtVideo(...)` produce structural percepts — dimensions,
palette, brightness, edge density, object mentions — that land in the
cycle like any other input and flow into memory. **Pairing:** vision
percepts + theory-of-mind → "what might the viewer believe about this
image?" (08-P7).

## Audio (`WithAudio()`)

`mind.Hear(...)` perceives sound inputs; the generation side renders
speech audio. Audio manipulation is real: `mind.EditAudio(...)` applies
edits, `mind.SeparateAudio(...)` splits sources, `mind.DescribeVoice(...)`
characterizes a voice. **Pairing:** TTS output + storytelling's arcs =
spoken mini-lessons (08-P5).

## Media generation (`WithMediaGeneration()`, `WithMusic()`)

`Generation/` produces image/video **specs** and synthesized speech
(WAV); a pluggable backend interface marks where a real generator plugs
in, while the spec layer is fully functional offline — structured,
saveable, deterministic from the mind's configuration. `Music/` ships
scale/structure-aware melody specs riding the same pipeline.
**Pairing:** media specs + coaching's progress bars for visual study
materials (08-P8); music + emotions — pick scales by current valence.

## Imaging & codecs (`Imaging/`)

Real image tooling: JPEG and GIF codecs, resize/palette/crop, and a
working GIF encoder — the mind can build animations from generated
frames, which is how video specs become actual files. **Pairing:**
GIF codec + storytelling: render a story arc frame by frame.

## The senses' common contract

Every sense capability implements can-handle → handle → `Percept` with
a modality, confidence and attributes. Percepts are the currency of the
perceive phase — your own senses plug into the same contract via
`WithModule(...)` / the capability interfaces.

## Writing your own module

```csharp
using Cognify.Core;

var mind = new MindBuilder("d")
    .WithModule(new DiaryModule())      // your CognitiveModuleBase subclass
    .Build();
```

Subclass the module base, decide what stimuli you handle, and return a
percept — the mind will call you every cycle.
