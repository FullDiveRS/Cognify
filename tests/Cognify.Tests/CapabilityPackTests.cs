using System.Text;
using Cognify.Core;
using Cognify.CodingAgent;
using Cognify.DataAnalytics;
using Cognify.Music;
using Cognify.Security;
using Cognify.Translation;
using Xunit;

namespace Cognify.Tests;

/// <summary>The five capability packs: agentic coding, data analytics &amp;
/// research, music generation, cyber security (defensive), translation &amp;
/// transcription — module behavior plus their static engines.</summary>
public class CapabilityPackTests
{
    private const string Csv = "age,salary,city\n25,40000,NYC\n32,52000,NYC\n41,61000,LA\n55,72000,LA\n61,30000,SF\n29,48000,SF";

    /// <summary>Runs one cognitive cycle through the real Mind with the
    /// module under test registered as a custom module; a capture module
    /// grabs the shared context so tests can inspect Bag entries.</summary>
    private static (MindResponse Response, CognitiveContext? Context) Process(ICognitiveModule module, Stimulus stimulus)
    {
        CognitiveContext? captured = null;
        var mind = MindBuilder.Create("Test")
            .WithModule(module)
            .WithModule(new CaptureModule(ctx => captured = ctx))
            .Build();
        var response = mind.Process(stimulus);
        return (response, captured);
    }

    private sealed class CaptureModule(Action<CognitiveContext> capture) : CognitiveModuleBase
    {
        public override string Name => "capture";
        public override int Order => 99;
        public override void Process(CognitiveContext context) => capture(context);
    }

    // ------------------------------------------------------------- analytics
    [Fact]
    public void Analytics_StatsMatchStdlibConvention()
    {
        var salaries = new[] { 40000.0, 52000.0, 61000.0, 72000.0, 30000.0, 48000.0 };
        var rows = ParseCsv(Csv);
        var stats = DataAnalyticsModule.ColumnStats(["age", "salary", "city"], rows, 1);
        Assert.Equal("numeric", stats.Kind);
        Assert.Equal(salaries.Average(), stats.Mean, 6);
        Assert.Equal(50000.0, stats.Median, 6);
    }

    [Fact]
    public void Analytics_PearsonMatches()
    {
        double[] xs = [25, 32, 41, 55, 61, 29];
        double[] ys = [40000, 52000, 61000, 72000, 30000, 48000];
        // Pearson of these samples: verify against hand-computed value bounds.
        double r = DataAnalyticsModule.Pearson(xs, ys);
        Assert.InRange(r, -0.2, 0.35);
        var (slope, _, r2) = DataAnalyticsModule.LinearRegression([1, 2, 3, 4], [2, 4, 6, 8]);
        Assert.Equal(2.0, slope, 6);
        Assert.Equal(1.0, r2, 6);
    }

    [Fact]
    public void Analytics_ModuleRoutesTables()
    {
        var (response, context) = Process(new DataAnalyticsModule(),
            Stimulus.Text("please analyze statistics:\n" + Csv));
        Assert.NotNull(response);
        Assert.Contains("rows", response!.Content);
        Assert.True(context!.Bag.ContainsKey("data_analytics.report"));
    }

    [Fact]
    public void Analytics_SummarizesText()
    {
        var summary = DataAnalyticsModule.SummarizeText(
            "Machine learning models need data. Data quality matters greatly. " +
            "Models trained on poor data fail. Good data pipelines matter for machine learning success.");
        Assert.True(summary.Summary.Length > 0);
        Assert.Contains("data", summary.Keywords);
        Assert.Equal(4, summary.Sentences);
    }

    private static List<string[]> ParseCsv(string csv) =>
        csv.Split('\n').Select(line => line.Split(',')).ToList();

    // ----------------------------------------------------------- coding agent
    [Fact]
    public void CodingAgent_AuditFindsIssues()
    {
        var findings = CodingAgentModule.AuditCode("def sum(x):\n\tprint(x)\n\treturn x\n", "python");
        Assert.Contains(findings, f => f.Message.Contains("shadows builtin"));
        Assert.Contains(findings, f => f.Message.Contains("debug print"));
    }

    [Fact]
    public void CodingAgent_ModuleEndToEnd()
    {
        var (response, context) = Process(new CodingAgentModule(),
            Stimulus.Text("write a python function that reverses a string"));
        Assert.NotNull(response);
        Assert.True(context!.Bag.ContainsKey("coding_agent.code"));
        var code = (string)context.Bag["coding_agent.code"];
        Assert.StartsWith("def ", code);
        var trace = (List<string>)context.Bag["coding_agent.trace"];
        Assert.StartsWith("plan:", trace[0]);
        Assert.Contains(trace, t => t.StartsWith("audit:"));
    }

    [Fact]
    public void CodingAgent_ClassTask()
    {
        var (response, _) = Process(new CodingAgentModule(),
            Stimulus.Text("create a class for a bank account"));
        Assert.NotNull(response);
        Assert.Contains("class ", response!.Content);
    }

    [Fact]
    public void CodingAgent_UnbalancedBracketsFlagged()
    {
        var findings = CodingAgentModule.AuditCode("def f(x:\n    return x\n", "python");
        Assert.Contains(findings, f => f.Severity == "high");
    }

    // ----------------------------------------------------------------- music
    [Fact]
    public void Music_ComposeDescribes()
    {
        var piece = MusicModule.Compose("compose a calm slow song in A minor at 90 bpm", 3);
        Assert.Equal(90, piece.Tempo);
        Assert.Contains("A", piece.Key);
        Assert.Equal(12, piece.Bars);
        Assert.Contains(piece.Notes, n => n.Voice == "melody");
        Assert.Contains(piece.Notes, n => n.Voice == "bass");
    }

    [Fact]
    public void Music_WavRenders()
    {
        var piece = MusicModule.Compose("an energetic dance song", 5);
        byte[] wav = MusicModule.RenderWav(piece);
        Assert.True(wav.Length > 44 + 22050);       // header + at least a second of audio
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
    }

    [Fact]
    public void Music_MidiStructure()
    {
        var midi = MusicModule.RenderMidi(MusicModule.Compose("a sad melody", 2));
        Assert.Equal("MThd", Encoding.ASCII.GetString(midi, 0, 4));
        Assert.Equal("MTrk", Encoding.ASCII.GetString(midi, 14, 4));
        int pos = 0;
        int chunks = 0;
        while (pos + 8 <= midi.Length)
        {
            var id = Encoding.ASCII.GetString(midi, pos, 4);
            int size = midi[pos + 4] | (midi[pos + 5] << 8) | (midi[pos + 6] << 16) | (midi[pos + 7] << 24);
            Assert.True(id is "MThd" or "MTrk");
            pos += 8 + size;
            chunks++;
        }
        Assert.Equal(5, chunks);                    // header + 4 tracks
    }

    [Fact]
    public void Music_ModuleRoutesAndIsDeterministic()
    {
        var (response, context) = Process(new MusicModule(), Stimulus.Text("compose a song about rain"));
        Assert.NotNull(response);
        Assert.True(context!.Bag.ContainsKey("music.wav"));
        Assert.True(context!.Bag.ContainsKey("music.midi"));
        var piece = (MusicModule.Composition)context.Bag["music.composition"]!;
        byte[] again = MusicModule.RenderWav(MusicModule.Compose("compose a song about rain", piece.Seed));
        Assert.Equal(((byte[])context.Bag["music.wav"]!).Length, again.Length);
    }

    // -------------------------------------------------------------- security
    [Fact]
    public void Security_AuditFindsRules()
    {
        var code = "def login(user, pw):\n" +
                   "    q = \"SELECT * FROM users WHERE name = \" + user\n" +
                   "    os.system(\"echo \" + user)\n" +
                   "    api_key = \"sk-live-abcdefgh123456\"\n" +
                   "    return eval(q)\n";
        var findings = SecurityModule.AuditCode(code);
        Assert.Contains(findings, f => f.RuleId == "SQLI-CONCAT");
        Assert.Contains(findings, f => f.RuleId == "OS-SYSTEM");
        Assert.Contains(findings, f => f.RuleId == "HARDCRED");
        Assert.Contains(findings, f => f.RuleId == "EVAL-USE");
        Assert.True(SecurityModule.SecurityScore(findings) < 100);
    }

    [Fact]
    public void Security_PasswordStrength()
    {
        var weak = SecurityModule.PasswordStrength("P@ssw0rd123");
        var strong = SecurityModule.PasswordStrength("correct-horse-battery-staple-9!");
        Assert.Equal("password", weak.WeakFragment);
        Assert.True(strong.Score > weak.Score);
        Assert.Contains(strong.Verdict, new[] { "strong", "very strong" });
    }

    [Fact]
    public void Security_LogBruteForce()
    {
        var log = string.Join("\n", Enumerable.Range(0, 6).Select(i =>
            $"Jan 1 10:00:0{i} sshd: Failed password for root from 10.0.0.5 port {i}"));
        var report = SecurityModule.AuditLog(log + "\nJan 1 10:01 GET /index.html 200");
        Assert.Contains(report.Findings, f => f.Contains("brute-force"));
    }

    [Fact]
    public void Security_ModuleRouting()
    {
        var log = string.Join("\n", Enumerable.Range(0, 6).Select(i =>
            $"Failed password for root from 10.0.0.5 attempt {i}"));
        var (logResponse, logContext) = Process(new SecurityModule(),
            Stimulus.Text("check this log for suspicious activity:\n" + log));
        Assert.NotNull(logResponse);
        Assert.Contains("Log screening", logResponse!.Content);

        var (pwResponse, _) = Process(new SecurityModule(),
            Stimulus.Text("how strong is this password: hunter2!"));
        Assert.NotNull(pwResponse);
        Assert.Contains("Password", pwResponse!.Content);
    }

    // ----------------------------------------------------------- translation
    [Fact]
    public void Translation_PhraseFirst()
    {
        Assert.Equal("muchas gracias", Phrasebook.TranslateText("thank you very much", "es").Translation.ToLowerInvariant());
        Assert.Equal("bonjour", Phrasebook.TranslateText("hello", "fr").Translation.ToLowerInvariant());
    }

    [Fact]
    public void Translation_WordFallbackMarksUnknown()
    {
        var result = Phrasebook.TranslateText("The dog and the quantum dragon", "es");
        Assert.Contains("perro", result.Translation);
        Assert.True(result.Coverage < 1.0);
        Assert.Contains("[quantum]", result.Translation);
    }

    [Fact]
    public void Translation_Streams()
    {
        var stream = new StreamTranslator("fr");
        var output = new List<string>();
        foreach (var chunk in new[] { "Hel", "lo! Thank", " you. Wat", "er please." })
            output.AddRange(stream.Feed(chunk));
        Assert.Equal(3, output.Count);
        Assert.Contains("bonjour", output[0].ToLowerInvariant());
        Assert.Contains("merci", output[1].ToLowerInvariant());
    }

    [Fact]
    public void Translation_ModuleRoutes()
    {
        var (response, _) = Process(new TranslationModule(),
            Stimulus.Text("translate \"good morning\" to french"));
        Assert.NotNull(response);
        Assert.Contains("bonjour", response!.Content.ToLowerInvariant());
    }

    [Fact]
    public void Transcription_DtwRecognizesEnrolledCommands()
    {
        const int rate = 8000;
        static double[] Tone(double freq, int rate)
        {
            var samples = new List<double>();
            for (int tone = 0; tone < 3; tone++)
            {
                int n = (int)(rate * 0.12);
                for (int i = 0; i < n; i++)
                    samples.Add(0.5 * Math.Sin(2 * Math.PI * freq * i / rate));
                samples.AddRange(new double[rate * 60 / 1000]);
            }
            return samples.ToArray();
        }
        var high = Tone(880, rate);
        var low = Tone(220, rate);
        var recognizer = new SpeechRecognizer();
        recognizer.Enroll("alert", high, rate);
        recognizer.Enroll("rumble", low, rate);
        Assert.Equal(["alert", "rumble"], recognizer.Labels());
        Assert.All(recognizer.Transcribe(high, rate), u => Assert.Equal("alert", u.Label));
        Assert.All(recognizer.Transcribe(low, rate), u => Assert.Equal("rumble", u.Label));
        // Sequence: high tones then low tones — recognized in order.
        var mixed = high.Concat(Enumerable.Repeat(0.0, rate * 300 / 1000)).Concat(low).ToArray();
        var labels = recognizer.Transcribe(mixed, rate).Select(u => u.Label).ToList();
        Assert.Equal("alert", labels[0]);
        Assert.Equal("rumble", labels[^1]);
    }

    // -------------------------------------------------------- builder wiring
    [Fact]
    public void Builder_EnablesNewPacks()
    {
        var mind = MindBuilder.Create("Spike")
            .WithCodingAgent().WithDataAnalytics().WithMusic().WithSecurity().WithTranslation()
            .Build();
        var names = mind.Modules.Select(m => m.Name).ToHashSet();
        Assert.Superset(new HashSet<string> { "coding_agent", "data_analytics", "music", "security", "translation" }, names);
    }

    [Fact]
    public void Builder_AllModulesIncludesNewPacks()
    {
        var mind = MindBuilder.Create("Full").WithAllModules().Build();
        var names = mind.Modules.Select(m => m.Name).ToHashSet();
        Assert.Contains("coding_agent", names);
        Assert.Contains("data_analytics", names);
        Assert.Contains("music", names);
        Assert.Contains("security", names);
        Assert.Contains("translation", names);
    }

    [Fact]
    public void Builder_MindSpeaksTranslation()
    {
        var mind = MindBuilder.Create("Poly").WithTranslation().Build();
        var response = mind.Process(Stimulus.Text("translate \"thank you\" to spanish"));
        Assert.Contains("gracias", response.Content.ToLowerInvariant());
    }
}
