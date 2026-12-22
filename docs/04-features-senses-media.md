# 04 — Senses and media in depth

Everything the mind can perceive and produce beyond text. All names are
real; capabilities attach via `MindBuilder.enable_*()`.

## Vision (`enable_vision()`)

`VisionCapability` perceives images: dimensions, palette, brightness,
edge density, object mentions. Feed it image bytes/paths through a
stimulus; the percept lands in the cycle like any other input, and
descriptions flow into memory. A pluggable backend interface lets a real
vision model take over detection when you provide one; without a
backend, the local analytical path still produces honest structural
percepts. **Pairing:** vision percepts + human_skills/theory_of_mind →
"what might the viewer believe about this image?" (08-P7).

## Audio (`enable_audio()`)

`AudioCapability` handles speech/audio stimuli — real WAV synthesis for
spoken output lives in the media generation capability; the audio
capability perceives sound inputs (and synthesizes speech audio when a
backend is provided). **Pairing:** TTS output + storytelling's arcs =
spoken mini-lessons (08-P5).

## Media generation (`enable_media_generation()`)

`MediaGenerationCapability` produces image/video **specs** and real
synthesized speech audio (WAV). A `MediaBackend` interface marks where a
real generator plugs in; the spec layer is fully functional offline —
every spec is structured, saveable and deterministic from the mind's
seed. **Pairing:** media specs + coaching's progress bars for visual
study materials (08-P8).

## Imaging & codecs (`cognify_media`)

The `cognify_media` tree ships real image tooling: JPEG and GIF codecs
(with tests in `tests/`), an imaging pipeline (resize, palette, crop)
and a working GIF encoder — the mind can build animations from generated
frames, which is how the media capability's video specs become actual
files. **Pairing:** GIF codec + storytelling: render a story arc frame
by frame.

## Music (`enable_media_generation()` media family)

Music specs (scale/structure aware) ride the same generation capability:
melody specs are deterministic from seed and can be rendered through the
audio path. **Pairing:** music + emotions — pick scales by current
valence.

## The senses' common contract

Every sense capability implements `can_handle(stimulus)` →
`handle(stimulus)` → `Percept` with a `modality`, `confidence` and
`attributes`. Percepts are the currency of the perceive phase — new
senses you write yourself plug into the same contract
(`with_capability(...)` accepts any `Capability` subclass).

## Writing your own capability

```python
from cognify.capabilities.base import Capability, Percept

class DiaryCapability(Capability):
    name = "diary"
    phase = "perceive"

    def can_handle(self, stimulus, ctx=None):
        return bool(getattr(stimulus, "text", ""))

    def handle(self, stimulus, ctx=None):
        return Percept(modality="diary", description="observed",
                       confidence=0.5, attributes={})

mind = MindBuilder("d").with_capability(DiaryCapability()).build()
```

That is the whole contract — the mind will call it every cycle.
