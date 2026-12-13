using System.Text;
using System.Text.RegularExpressions;
using Cognify.Core;

namespace Cognify.Music;

/// <summary>
/// Music generation: composes structured multi-voice pieces and renders them
/// as WAV audio AND a standard MIDI file — pure BCL. A prompt (mood, tempo,
/// key) becomes a plan (intro/verse/chorus/outro, a mood chord progression, a
/// melody walking chord tones with rhythm patterns, bass + arpeggio voices),
/// then a 16-bit PCM WAV through its own synth voices and a Type-1 Standard
/// MIDI File any player can open. Same seed, same song.
/// </summary>
public sealed class MusicModule : CognitiveModuleBase
{
    private static readonly Regex Triggers = new(
        @"\b(compose|song|melody|music|tune|jingle|theme|soundtrack|chord|hum|beat)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Dictionary<string, MoodSpec> Moods = new()
    {
        ["happy"] = new MoodSpec(new[] { 0, 2, 4, 5, 7, 9, 11 }, "maj", new[] { 0, 4, 5, 3 }, 118),
        ["sad"] = new MoodSpec(new[] { 0, 2, 3, 5, 7, 8, 10 }, "min", new[] { 0, 5, 2, 6 }, 72),
        ["epic"] = new MoodSpec(new[] { 0, 2, 3, 5, 7, 8, 10 }, "min", new[] { 0, 6, 5, 6 }, 96),
        ["calm"] = new MoodSpec(new[] { 0, 2, 4, 5, 7, 9, 11 }, "maj", new[] { 0, 3, 5, 4 }, 84),
        ["energetic"] = new MoodSpec(new[] { 0, 2, 4, 5, 7, 9, 11 }, "maj", new[] { 0, 4, 3, 4 }, 132),
    };

    private static readonly int[][] Rhythms =
    [
        [0, 0, 1, 1, 2, 0, 3, 0, 3, 1],          // (start, len) pairs flattened
        [0, 1, 1, 0, 2, 1, 3, 1, 4, 0],
        [0, 0, 1, 0, 2, 1, 3, 0, 3, 1],
    ];

    /// <inheritdoc />
    public override string Name => "music";

    /// <inheritdoc />
    public override int Order => 61;   // action band: it produces assets

    /// <inheritdoc />
    public override void Process(CognitiveContext context)
    {
        string text = context.Stimulus.Content ?? "";
        if (text.Length == 0 || !Triggers.IsMatch(text)) return;
        var lowered = text.ToLowerInvariant();
        if (new[] { "stop", "silence", "mute" }.Any(w => lowered.Contains(w))) return;

        int seed = 7;
        if (context.Stimulus.Metadata.TryGetValue("seed", out var seedText) &&
            int.TryParse(seedText, out var parsed)) seed = parsed;
        var piece = Compose(text, seed);
        var wav = RenderWav(piece);
        var midi = RenderMidi(piece);

        context.Bag["music.composition"] = piece;
        context.Bag["music.wav"] = wav;
        context.Bag["music.midi"] = midi;
        context.Response = new ResponseDraft(
            piece.Describe() + $" I rendered it as {wav.Length} bytes of 16-bit WAV and a {midi.Length}-byte MIDI file (seed {piece.Seed}).",
            0.7, 866, "music");
    }

    /// <summary>Composes a piece from a text prompt (deterministic for a seed).</summary>
    public static Composition Compose(string prompt, int seed = 7)
    {
        var rng = new Random(seed);
        var lowered = prompt.ToLowerInvariant();
        string mood = Moods.Keys.FirstOrDefault(lowered.Contains) ??
            (new[] { "rain", "loss", "cry", "melanchol", "slow" }.Any(lowered.Contains) ? "sad"
             : new[] { "fast", "dance", "workout", "run" }.Any(lowered.Contains) ? "energetic" : "happy");
        var spec = Moods[mood];
        int tempo = spec.Tempo;
        var tempoMatch = Regex.Match(lowered, @"(\d{2,3})\s*bpm");
        if (tempoMatch.Success) tempo = Math.Clamp(int.Parse(tempoMatch.Groups[1].Value), 40, 200);
        string key;
        var keyMatch = Regex.Match(lowered, @"\bin ([a-g])(#?)\s*(maj|min)");
        bool minor = spec.Quality == "min";
        if (keyMatch.Success)
        {
            key = keyMatch.Groups[1].Value.ToUpperInvariant() + keyMatch.Groups[2].Value;
            minor = keyMatch.Groups[3].Value.StartsWith("min", StringComparison.Ordinal);
        }
        else
        {
            key = new[] { "C", "G", "D", "A", "E", "F" }[rng.Next(6)];
        }
        int[] steps = minor ? new[] { 0, 2, 3, 5, 7, 8, 10 } : new[] { 0, 2, 4, 5, 7, 9, 11 };
        int baseNote = PitchNameToSemitone(key);

        var sections = new[] { ("intro", 2), ("verse", 4), ("chorus", 4), ("outro", 2) };
        int bars = sections.Sum(s => s.Item2);
        var notes = new List<NoteEvent>();
        var chords = new List<string>();
        double beat = 0;
        foreach (var (section, sectionBars) in sections)
        {
            for (int bar = 0; bar < sectionBars; bar++)
            {
                int degree = spec.Progression[bar % spec.Progression.Length];
                int rootMidi = 48 + baseNote + steps[degree];
                string quality = minor ? "min" : "maj";
                int third = steps[degree] + (minor ? 3 : 4);
                chords.Add(PitchName(rootMidi) + quality);
                int[] chordPitches = [rootMidi, rootMidi + third, rootMidi + fifthOf(steps, degree, minor)];

                notes.Add(new NoteEvent(beat, 4.0, rootMidi - 12, "chords"));
                notes.Add(new NoteEvent(beat, 2.0, rootMidi - 12, "bass"));
                notes.Add(new NoteEvent(beat + 2.0, 2.0, rootMidi - 5, "bass"));
                if (section == "chorus")
                    for (int k = 0; k < 8; k++)
                        notes.Add(new NoteEvent(beat + k * 0.5, 0.45, chordPitches[k % 3] + 12, "arp"));
                var rhythm = Rhythms[rng.Next(Rhythms.Length)];
                int? lastPitch = null;
                for (int r = 0; r + 1 < rhythm.Length; r += 2)
                {
                    double offset = rhythm[r];
                    double length = Math.Max(0.5, rhythm[r + 1]);
                    if (section == "intro" && offset > 2.0) continue;
                    int pitch;
                    double roll = rng.NextDouble();
                    if (roll < 0.55) pitch = chordPitches[rng.Next(chordPitches.Length)] + 12;
                    else if (lastPitch is not null)
                        pitch = Math.Clamp(lastPitch.Value + new[] { -2, -1, 1, 2 }[rng.Next(4)], 48, 84);
                    else pitch = 60 + steps[rng.Next(steps.Length)] + baseNote - 12;
                    notes.Add(new NoteEvent(beat + offset, length * 0.9, pitch, "melody"));
                    lastPitch = pitch;
                }
                beat += 4.0;
            }
        }
        return new Composition(key + (minor ? " min" : " maj"), mood, tempo,
            sections.Select(s => s.Item1).ToList(), chords, notes, bars, seed);
    }

    private static int fifthOf(int[] steps, int degree, bool minor) => steps[degree] + 7;

    /// <summary>Renders the piece to 16-bit mono PCM WAV with soft synth voices.</summary>
    public static byte[] RenderWav(Composition piece, int rate = 22050)
    {
        double secondsPerBeat = 60.0 / piece.Tempo;
        double total = piece.Notes.Max(n => n.Start + n.Duration) * secondsPerBeat + 1.0;
        int nSamples = (int)(total * rate);
        var mix = new double[nSamples];
        foreach (var note in piece.Notes)
        {
            double freq = 440.0 * Math.Pow(2.0, (note.Pitch - 69) / 12.0);
            double startS = note.Start * secondsPerBeat;
            double durS = note.Duration * secondsPerBeat;
            var (amp, harmonics, attack, release) = note.Voice switch
            {
                "melody" => (0.30, new[] { 1.0, 0.25, 0.1 }, 0.01, 0.05),
                "chords" => (0.16, new[] { 1.0, 0.3, 0.12 }, 0.15, 0.3),
                "bass" => (0.26, new[] { 1.0, 0.2 }, 0.01, 0.08),
                _ => (0.14, new[] { 1.0, 0.15 }, 0.005, 0.03),
            };
            int startI = Math.Max(0, (int)(startS * rate));
            int endI = Math.Min(nSamples, (int)((startS + durS) * rate));
            int span = endI - startI;
            if (span <= 0) continue;
            int attackN = Math.Max(1, (int)(attack * rate));
            int releaseN = Math.Max(1, (int)(release * rate));
            for (int i = 0; i < span; i++)
            {
                double t = i / (double)rate;
                double env = i < attackN ? i / (double)attackN
                    : i > span - releaseN ? Math.Max(0.0, (span - i) / (double)releaseN) : 1.0;
                double value = 0;
                for (int k = 0; k < harmonics.Length; k++)
                    value += harmonics[k] * Math.Sin(2.0 * Math.PI * freq * (k + 1) * t);
                mix[startI + i] += amp * env * value;
            }
        }
        double peak = 1e-6;
        foreach (var v in mix) peak = Math.Max(peak, Math.Abs(v));
        double scale = 0.85 / peak;
        using var output = new MemoryStream();
        using (var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + nSamples * 2);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short)1);            // PCM
            writer.Write((short)1);            // mono
            writer.Write(rate);
            writer.Write(rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(nSamples * 2);
            foreach (var v in mix)
            {
                double scaled = Math.Clamp(v * scale, -1.0, 1.0);
                writer.Write((short)(scaled * 32767));
            }
        }
        return output.ToArray();
    }

    /// <summary>Renders the piece as a Type-1 Standard MIDI File (480 ticks/beat):
    /// tempo meta + one track per voice group, note on/off with delta times.</summary>
    public static byte[] RenderMidi(Composition piece)
    {
        const int TicksPerBeat = 480;
        var tracks = new List<(int Track, double Start, double End, int Pitch)>();
        foreach (var note in piece.Notes)
        {
            int track = note.Voice switch { "melody" => 0, "arp" => 1, _ => 2 };
            tracks.Add((track, note.Start, note.Start + note.Duration, Math.Clamp(note.Pitch, 0, 127)));
        }
        using var output = new MemoryStream();
        using (var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes("MThd"));
            writer.Write(6);
            writer.Write((short)1);            // format 1
            writer.Write((short)4);            // tempo + 3 voice tracks
            writer.Write((short)TicksPerBeat);
            long microsPerBeat = (long)Math.Round(60_000_000.0 / piece.Tempo);
            var tempoEvents = new List<(long Tick, byte[] Data)>
            {
                (0, new byte[] { 0xFF, 0x51, 0x03,
                    (byte)(microsPerBeat >> 16), (byte)(microsPerBeat >> 8), (byte)microsPerBeat }),
                (0, Encoding.ASCII.GetBytes(piece.Key.Take(8).ToArray())),
            };
            WriteTrack(writer, tempoEvents);
            for (int track = 0; track < 3; track++)
            {
                var events = tracks.Where(t => t.Track == track)
                    .SelectMany(t => new[]
                    {
                        (Tick: (long)Math.Round(t.Start * TicksPerBeat), Data: new byte[] { 0x90, (byte)t.Pitch, 80 }),
                        (Tick: (long)Math.Round(t.End * TicksPerBeat), Data: new byte[] { 0x80, (byte)t.Pitch, (byte)0 }),
                    })
                    .OrderBy(e => e.Tick).ToList();
                WriteTrack(writer, events);
            }
        }
        return output.ToArray();
    }

    private static void WriteTrack(BinaryWriter writer, List<(long Tick, byte[] Data)> events)
    {
        using var body = new MemoryStream();
        using (var bodyWriter = new BinaryWriter(body, Encoding.UTF8, leaveOpen: true))
        {
            long last = 0;
            foreach (var (tick, data) in events)
            {
                WriteVarLen(bodyWriter, Math.Max(0, tick - last));
                bodyWriter.Write(data);
                last = tick;
            }
            WriteVarLen(bodyWriter, 0);
            bodyWriter.Write(new byte[] { 0xFF, 0x2F, 0x00 });   // end of track
        }
        writer.Write(Encoding.ASCII.GetBytes("MTrk"));
        writer.Write((int)body.Length);
        body.Position = 0;
        body.CopyTo(writer.BaseStream);
    }

    private static void WriteVarLen(BinaryWriter writer, long value)
    {
        if (value < 0x80) { writer.Write((byte)value); return; }
        var bytes = new List<byte>();
        while (value > 0)
        {
            bytes.Insert(0, (byte)(0x80 | (value & 0x7F)));
            value >>= 7;
        }
        bytes[^1] &= 0x7F;
        foreach (var b in bytes) writer.Write(b);
    }

    private static int PitchNameToSemitone(string name)
    {
        var names = new[] { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        int index = Array.IndexOf(names, name);
        return index < 0 ? 0 : index;
    }

    private static string PitchName(int midi)
    {
        var names = new[] { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        return names[((midi % 12) + 12) % 12];
    }

    /// <summary>One note: start/duration in beats from the piece start, MIDI pitch, voice.</summary>
    public sealed record NoteEvent(double Start, double Duration, int Pitch, string Voice);

    /// <summary>A full composed piece.</summary>
    public sealed record Composition(string Key, string Mood, int Tempo,
        List<string> Sections, List<string> Chords, List<NoteEvent> Notes, int Bars, int Seed)
    {
        /// <summary>One-line human description.</summary>
        public string Describe() =>
            $"A {Mood} piece in {Key}, {Tempo} BPM, {Bars} bars across {string.Join(" → ", Sections)}; " +
            $"chords: {string.Join(", ", Chords.Distinct().Take(8))}.";
    }

    private sealed record MoodSpec(int[] Steps, string Quality, int[] Progression, int Tempo);
}
