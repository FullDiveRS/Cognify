# 22 — Translation pack

> **C#:** `src/Cognify/Translation/TranslationModule.cs` · **Python:** not ported (the 11-language phrasebook lives in `cognify/capabilities/multilingual.py` instead) · **Tests:** `CapabilityPackTests`

## What it is

An offline translator with a phrase-first design plus a small-vocabulary **speech-command recognizer**: English ↔ Spanish / French / German / Chinese, sentence-at-a-time streaming, and DTW-based command recognition over raw PCM. Part of the capability packs — **C#-only** in this release (Python has the broader-but-shallower phrasebook; see [21 — Multilingual](21-multilingual.md)).

## Targets and parsing

Targets are `en`, `es`, `fr`, `de`, `zh` and the reverse directions. `ParseTarget` understands "translate X to German" with aliases (`spanish`/`español`/`es`, `french`/`français`/`fr`, `german`/`deutsch`/`de`, `chinese`/`mandarin`/`zh`, `english`/`en`). Unknown targets **throw** instead of guessing.

## Phrasebook translation

`Phrasebook.TranslateText(text, target)` matches 16 stored phrases longest-first (greetings, thanks, courtesy), falls back to a 20-entry word dictionary word-by-word with `[unknown]` markers, and reports honest **coverage**: `TranslationResult(Translation, Coverage, SourceText)`. A 40%-covered translation never pretends to be complete. The module speaks the translation and states the coverage; source tag `"translation"`.

## StreamTranslator

`new StreamTranslator(target)` — feed chunks with `Feed(chunk)`; each **completed sentence** (terminator arrives) is translated the moment it completes, so chat overlays and captions stay live; `Flush()` drains the tail. Buffering is per sentence, never per session.

## Speech commands

`SpeechRecognizer` turns raw mono PCM into labels:

- **Frames**: 25 ms with 10 ms hop; features per frame = energy, zero-crossing rate, 8 log-spaced **Goertzel** tone bins.
- **Segmentation**: energy-VAD.
- **Matching**: band-constrained **DTW** against enrolled templates; distance above `Threshold` (default 0.55, `TranslationOptions.RecognitionThreshold`) counts as unknown.
- **API**: `Enroll(label, samples, rate)` registers spoken examples per command ("lights on"); `Transcribe(samples, rate)` → `List<Utterance(Start, End, Label, Distance)>`; `Transcript` renders them (unknown spans as `[?]`); `Labels()` lists enrolled labels. Wire a recognizer with `TranslationOptions`' `t.Recognizer` assignment.

## Wiring & example

```csharp
var poly = MindBuilder.Create("Vera")
    .WithTranslation(t => { t.RecognitionThreshold = 0.5; })
    .Build();
var reply = poly.Ask("translate good morning to spanish");  // "buenos días" (coverage stated)

var stream = new Cognify.Translation.StreamTranslator("fr");
foreach (var line in stream.Feed("Hello there. How are you?")) Console.WriteLine(line);
stream.Flush();
```

## Options & defaults

`TranslationOptions`: `Enabled = true`, `RecognitionThreshold = 0.55`, fluent `.Enable(bool)` — plus the recognizer assignment for hosts that enroll their own commands.

## Python twin

**Not ported** as this pack. Python's `multilingual` capability carries script detection + an 11-language phrasebook + mini dictionary; the media capability instead *generates* spoken WAV from speech intents. The full translator, `StreamTranslator` and DTW recognizer are C#-only (parity matrix in [DOCUMENTATION.md §12](../DOCUMENTATION.md)).

## Gotchas

- The phrasebook is deliberately small and honest — this is an offline fallback, not a translation service.
- `StreamTranslator` translates on sentence terminators; unterminated text waits in the buffer until `Flush`.
- DTW recognition is template-based: enrollment quality (clean, consistent samples at one sample rate) is everything.
