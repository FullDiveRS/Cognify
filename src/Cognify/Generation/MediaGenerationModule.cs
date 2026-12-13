using System.Globalization;
using System.Text.RegularExpressions;
using Cognify.Core;

namespace Cognify.Generation;

/// <summary>
/// The media generation module: lets the mind create, not just perceive.
/// It recognizes generation intents in text ("generate an image of...",
/// "create a video of...", "say hello", "make a sound of...", "sing...")
/// and produces <see cref="MediaArtifact"/>s via the configured
/// <see cref="IMediaBackend"/>. Prompts keep their original casing, and a
/// size written in the request ("... at 800x600") is honored.
/// All artifacts are kept in a bounded gallery and announced on the
/// <c>Mind.MediaGenerated</c> event.
/// </summary>
public sealed class MediaGenerationModule : CognitiveModuleBase
{
    private const RegexOptions Flags = RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // "generate/create/make/draw/paint an image/picture/photo of X"
    private static readonly Regex ImageIntent = new(
        @"\b(?:generate|create|make|draw|paint|render)\s+(?:me\s+)?(?:an?\s+)?(?:image|picture|photo|drawing|illustration|portrait|poster|logo|painting|artwork|wallpaper)s?\s*(?:of\s+|showing\s+|depicting\s+)?(?<what>.*)$",
        Flags);

    // "draw a cat" (no medium word at all)
    private static readonly Regex DrawIntent = new(
        @"^\s*(?:please\s+)?(?:can\s+you\s+|could\s+you\s+|would\s+you\s+)?draw\s+(?:me\s+)?(?:an?\s+)?(?<what>.+)$",
        Flags);

    // "make a gif of X" / "animate X"
    private static readonly Regex GifIntent = new(
        @"\b(?:(?:generate|create|make)\s+(?:an?\s+)?(?:gif|animated\s+(?:gif|image|picture|sticker)|animation)|animate)\s*(?:of\s+|showing\s+)?(?<what>.*?)(?:\s+for\s+(?<secs>\d+(?:\.\d+)?)\s*seconds?)?\s*$",
        Flags);

    // "generate/create/make a video/clip of X (for N seconds)"
    private static readonly Regex VideoIntent = new(
        @"\b(?:generate|create|make|render|record)\s+(?:an?\s+)?(?:video|clip|movie|film|footage)\s*(?:of\s+|showing\s+)?(?<what>.*?)(?:\s+for\s+(?<secs>\d+(?:\.\d+)?)\s*seconds?)?\s*$",
        Flags);

    // "compose music about X" / "make a song about X"
    private static readonly Regex MusicIntent = new(
        @"\b(?:compose|write|make|create|play|sing|perform)\s+(?:me\s+|us\s+)?(?:an?\s+)?(?:music|song|melody|tune|lullaby|anthem|track|beat|piece|rhythm|chord\s+progression)\b\s*(?:about|of|for|called|named|like|that\s+sounds\s+like)?\s*(?<what>.*)$",
        Flags);

    // "sing happy birthday" — the song is whatever follows the verb.
    private static readonly Regex SingIntent = new(
        @"^\s*(?:please\s+)?(?:can\s+you\s+|could\s+you\s+|would\s+you\s+)?sing\s+(?:me\s+|us\s+|something\s+)?(?<what>.+)$",
        Flags);

    // "sing for me" / "play some music" — no subject at all.
    private static readonly Regex BareMusicIntent = new(
        @"^\s*(?:please\s+)?(?:can\s+you\s+|could\s+you\s+)?(?:sing|hum|play\s+(?:some\s+)?music|make\s+music)\s*(?:for\s+me|to\s+me|please|[.!])*\s*$",
        Flags);

    // "say X" / "speak X" / "read X aloud" — SPEECH GENERATION intent.
    // Deliberately strict: the imperative must START the message, so a
    // sentence that merely CONTAINS "say" ("do you know what memories
    // are... if so say yes and if not say no") stays a normal
    // conversational turn instead of hijacking the TTS path. Quoted
    // payloads ("say \"hello\"") still match anywhere.
    private static readonly Regex SpeechIntent = new(
        @"^\s*(?:please\s+)?(?:can\s+you\s+|could\s+you\s+|would\s+you\s+)?(?:say|speak|read\s+aloud|read\s+out(?:\s+loud)?|voice|pronounce|repeat)\s+(?:the\s+words\s+|this\s*:?\s*|the\s+following\s+|after\s+me\s*:?\s*)?(?<what>.+?)\s*[.!]?\s*$",
        Flags);

    // Quoted speech anywhere: 'say "good morning"' mid-sentence.
    private static readonly Regex QuotedSpeechIntent = new(
        @"\b(?:say|speak|repeat|read)\s+(?:the\s+words\s+|this\s*:?\s*)?[""\u201C](?<what>[^""\u201D]+)[""\u201D]",
        Flags);

    // "make a sound of X" / "generate audio of X" / "synthesize X"
    private static readonly Regex AudioIntent = new(
        @"\b(?:make|generate|create|synthesize|produce|play)\s+(?:an?\s+)?(?:sound|audio|noise|tone|sfx|sound\s+effects?|beep|ringtone)\b\s*(?:of|like|for|about)?\s*(?<what>.*)$",
        Flags);
    private static readonly Regex SynthesizeIntent = new(
        @"^\s*(?:please\s+)?synthesize\s+(?:an?\s+)?(?<what>.+)$", Flags);

    // A size written in the request: "800x600", "1920 × 1080", "640 by 480".
    private static readonly Regex SizeHint = new(
        @"(?:\b(?:at|in|with|sized?)\s+)?\b(?<w>\d{2,5})\s*(?:x|\u00D7|\*|by)\s*(?<h>\d{2,5})\b\s*(?:pixels?|px)?",
        Flags);

    // Conditional sentences are conversation, not dictation ("... if so say yes").
    private static readonly Regex Conditional = new(@"\bif\b", Flags);

    private readonly GenerationOptions _options;
    private readonly object _gate = new();
    private readonly Queue<MediaArtifact> _gallery;
    private int _generated;

    /// <summary>Creates the module. Pass a custom backend for custom generation;
    /// by default every request is really rendered (PNG/GIF/AVI/WAV) with the
    /// sizes and frame rate configured in <paramref name="options"/>.</summary>
    public MediaGenerationModule(GenerationOptions options, IMediaBackend? backend = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        Backend = backend ?? options.Backend as IMediaBackend
                  ?? RenderingMediaBackend.FromOptions(options);
        _gallery = new Queue<MediaArtifact>(Math.Max(1, options.GalleryCapacity));
    }

    /// <inheritdoc />
    public override string Name => "generation";

    /// <inheritdoc />
    public override int Order => 47; // action band: response set here is kept by thinking (order 50)

    /// <summary>The active media backend.</summary>
    public IMediaBackend Backend { get; }

    /// <summary>How many artifacts have been generated.</summary>
    public int GeneratedCount { get { lock (_gate) return _generated; } }

    /// <summary>The bounded gallery of recent artifacts, newest first.</summary>
    public IReadOnlyList<MediaArtifact> Gallery
    {
        get { lock (_gate) return _gallery.Reverse().ToList(); }
    }

    /// <summary>Generates an artifact programmatically (also used by the cycle).</summary>
    public MediaArtifact Generate(string prompt, MediaType type, double seconds = 0, string style = "")
    {
        var request = new GenerationRequest(prompt, type, seconds, style);
        var artifact = Backend.Generate(request);

        lock (_gate)
        {
            _generated++;
            _gallery.Enqueue(artifact);
            while (_gallery.Count > Math.Max(1, _options.GalleryCapacity))
                _gallery.Dequeue();
        }

        Host?.RaiseMediaGenerated(artifact);
        Host?.Stream?.Add("generation", $"created {artifact.Type}: {artifact.Describe()}");
        return artifact;
    }

    /// <summary>
    /// Generates from an explicit request (size hints included) and records
    /// the artifact in the gallery.
    /// </summary>
    public MediaArtifact Generate(GenerationRequest request)
    {
        var artifact = Backend.Generate(request);
        lock (_gate)
        {
            _generated++;
            _gallery.Enqueue(artifact);
            while (_gallery.Count > Math.Max(1, _options.GalleryCapacity))
                _gallery.Dequeue();
        }
        Host?.RaiseMediaGenerated(artifact);
        Host?.Stream?.Add("generation", $"created {artifact.Type}: {artifact.Describe()}");
        return artifact;
    }

    /// <inheritdoc />
    public override void Process(CognitiveContext context)
    {
        if (context.Stimulus.Kind is StimulusKind.Image or StimulusKind.Audio or StimulusKind.Video or StimulusKind.Feedback)
            return;

        var text = context.EffectiveContent;
        if (string.IsNullOrWhiteSpace(text)) return;

        var intent = MatchIntent(text, Host?.Name, _options.DefaultVideoSeconds);
        if (intent is null) return;

        // A size written into the request ("... at 800x600") is honored and
        // removed from the prompt so it is not drawn into the caption.
        string prompt = intent.Value.prompt;
        var size = ParseSizeHint(prompt);
        if (size is not null)
            prompt = WithoutSizeHint(prompt);
        var artifact = Generate(new GenerationRequest(prompt, intent.Value.type, intent.Value.seconds,
            intent.Value.style, size?.Width ?? 0, size?.Height ?? 0));
        context.Bag["media.artifact"] = artifact;

        if (context.Response is null)
        {
            string extra = artifact.Data is not null
                ? $" The real {artifact.Extension.TrimStart('.').ToUpperInvariant()} bytes are attached."
                : "";
            context.Response = new ResponseDraft(
                $"Done — I generated {artifact.Type.ToString().ToLowerInvariant()} media for \"{artifact.Prompt}\". {artifact.Describe()}.{extra}",
                0.6, 870, "media-generation");
        }
    }

    /// <summary>
    /// Classifies a sentence as a generation intent. Public so hosts and
    /// tests can preview what the mind would do with a request.
    /// </summary>
    public static (string prompt, MediaType type, double seconds, string style)? MatchIntent(
        string text, string? mindName = null, double defaultSeconds = 0)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var body = StripAddress(text.Trim(), mindName);
        if (body.Length == 0) return null;

        var image = ImageIntent.Match(body);
        if (image.Success)
            return Finish(image, MediaType.Image, "", 0, fallbackPrompt: "an abstract scene");

        var gif = GifIntent.Match(body);
        if (gif.Success)
            return Finish(gif, MediaType.Gif, "", SecondsOf(gif, defaultSeconds), fallbackPrompt: "a gentle animation");

        var video = VideoIntent.Match(body);
        if (video.Success)
            return Finish(video, MediaType.Video, "", SecondsOf(video, defaultSeconds), fallbackPrompt: "a gentle animation");

        if (BareMusicIntent.IsMatch(body))
            return (Clean(body), MediaType.Audio, 0, "music");

        var music = MusicIntent.Match(body);
        if (music.Success)
            return Finish(music, MediaType.Audio, "music", 0, fallbackToWholeText: true);

        var sing = SingIntent.Match(body);
        if (sing.Success)
            return Finish(sing, MediaType.Audio, "music", 0);

        if (!Conditional.IsMatch(body))
        {
            var speech = SpeechIntent.Match(body);
            if (speech.Success)
            {
                string what = speech.Groups["what"].Value;
                var quoted = Quoted(what);
                return (Clean(quoted ?? what), MediaType.Speech, 0, "");
            }
        }

        var quotedSpeech = QuotedSpeechIntent.Match(body);
        if (quotedSpeech.Success)
            return (Clean(quotedSpeech.Groups["what"].Value), MediaType.Speech, 0, "");

        var audio = AudioIntent.Match(body);
        if (audio.Success)
            return Finish(audio, MediaType.Audio, "", 0, fallbackToWholeText: true);

        var synthesize = SynthesizeIntent.Match(body);
        if (synthesize.Success)
            return Finish(synthesize, MediaType.Audio, "", 0);

        var draw = DrawIntent.Match(body);
        if (draw.Success)
            return Finish(draw, MediaType.Image, "", 0);

        return null;
    }

    private static (string, MediaType, double, string)? Finish(Match match, MediaType type, string style, double seconds,
        bool fallbackToWholeText = false, string? fallbackPrompt = null)
    {
        string what = match.Groups["what"].Value;
        if (string.IsNullOrWhiteSpace(what))
        {
            if (fallbackToWholeText) return (Clean(match.Value), type, seconds, style);
            return fallbackPrompt is null ? null : (fallbackPrompt, type, seconds, style);
        }
        return (Clean(what), type, seconds, style);
    }

    private static double SecondsOf(Match match, double fallback)
    {
        var group = match.Groups["secs"];
        return group.Success && double.TryParse(group.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? seconds
            : fallback;
    }

    /// <summary>Strips a leading address ("Yume, ..." / "Yume: ..." / "please ...").</summary>
    private static string StripAddress(string text, string? mindName)
    {
        string body = text;
        if (!string.IsNullOrWhiteSpace(mindName))
        {
            var name = mindName.Trim();
            if (body.Length > name.Length + 1 &&
                body.StartsWith(name, StringComparison.OrdinalIgnoreCase) &&
                char.IsPunctuation(body[name.Length]))
                body = body[(name.Length + 1)..].TrimStart();
        }
        if (body.StartsWith("please ", StringComparison.OrdinalIgnoreCase))
            body = body[7..];
        return body;
    }

    private static string? Quoted(string text)
    {
        var match = QuotedSpeechIntent.Match("say " + text);
        return match.Success ? match.Groups["what"].Value : null;
    }

    /// <summary>Parses a size written in the prompt ("800x600"); null when absent or implausible.</summary>
    public static (int Width, int Height)? ParseSizeHint(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return null;
        var match = SizeHint.Match(prompt);
        if (!match.Success) return null;
        int width = int.Parse(match.Groups["w"].Value, CultureInfo.InvariantCulture);
        int height = int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture);
        if (width < 16 || height < 16 || width > 8192 || height > 8192) return null;
        return (width, height);
    }

    /// <summary>Prompt with the size hint removed ("a cat at 800x600" → "a cat").</summary>
    public static string WithoutSizeHint(string prompt) =>
        SizeHint.Replace(prompt, " ").Replace("  ", " ").Trim();

    private static string Clean(string prompt) =>
        Regex.Replace(prompt.Trim().TrimEnd('.', '!', '?'), @"^(an?|the)\s+", "", Flags).Trim();
}
