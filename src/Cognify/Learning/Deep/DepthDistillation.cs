// Depth Distillation — compress a loop transformer's depth, keep its mind.
// Round 31, python parity of cognify/learning/distillation.py: the deep
// stack (Loop = D) greedily continues the corpus contexts; the SAME
// weight-tied stack is then fine-tuned at Loop = D' on those teacher
// sentences, and parity (top-1 agreement + probability on the teacher's
// choice) is measured before and after. The model stays at the cheap
// depth — same weights, fewer block-stack applications per pass.
namespace Cognify.Learning.Deep;

/// <summary>What one distillation run did and whether it worked.</summary>
public sealed record DepthDistillationReport(
    int TeacherLoop, int StudentLoop, int SyntheticSentences, int ContextsChecked,
    double AgreementBefore, double AgreementAfter,
    double ProbTeacherBefore, double ProbTeacherAfter,
    int Epochs, double? FinalLoss, double Seconds)
{
    /// <summary>Honest verdict: both parity metrics moved the right way.</summary>
    public bool Improved() =>
        AgreementAfter >= AgreementBefore && ProbTeacherAfter >= ProbTeacherBefore;

    public override string ToString() =>
        $"depth distillation loop {TeacherLoop}->{StudentLoop}: " +
        $"agreement {AgreementBefore:0.00}->{AgreementAfter:0.00}, " +
        $"prob {ProbTeacherBefore:0.00}->{ProbTeacherAfter:0.00} " +
        $"({(Improved() ? "improved" : "no gain")})";
}

/// <summary>Distills teacher depth into student depth on one loop transformer.</summary>
public sealed class DepthDistiller
{
    private const int GenTokens = 3;         // greedy continuation tokens per sentence
    private const int EvalContexts = 24;     // contexts sampled for the parity check
    private readonly TransformerLM _model;
    private readonly IReadOnlyList<string> _corpus;
    private readonly int _teacherLoop;
    private readonly int _studentLoop;

    public DepthDistiller(TransformerLM model, IReadOnlyList<string> corpus,
                          int teacherLoop = 4, int studentLoop = 2)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _corpus = corpus ?? throw new ArgumentNullException(nameof(corpus),
            "depth distillation needs the model's own text as the label source");
        if (teacherLoop is < 1 or > 8)
            throw new ArgumentException($"teacherLoop ({teacherLoop}) must be between 1 and 8");
        if (studentLoop is < 1 or > 8)
            throw new ArgumentException($"studentLoop ({studentLoop}) must be between 1 and 8");
        if (teacherLoop <= studentLoop)
            throw new ArgumentException(
                "teacherLoop must exceed studentLoop (distillation compresses depth, not grows it)");
        _teacherLoop = teacherLoop;
        _studentLoop = studentLoop;
    }

    public DepthDistillationReport Distill(int epochs = 2, double? lr = null)
    {
        var start = DateTime.UtcNow;
        // the model's own corpus is the label source
        foreach (var line in _corpus) _model.Observe(line);
        if (!_model.IsTrained) _model.Train(1);   // fresh stack: one pass first

        var contexts = SampleContexts();
        var before = Parity(contexts);

        // 1) teacher labels: greedy continuations at the deep depth
        var synthetic = TeacherSentences(contexts);

        // 2) student fine-tune: same weights, shallow depth, TEACHER's
        //    sentences only — training on the raw corpus here would pull
        //    the shallow pass away from the teacher's decisions.
        _model.SetConfig(_model.Config with { Loop = _studentLoop });
        _model.ReplaceBuffer(synthetic);
        var opts = new TransformerTrainOptions
        { Epochs = Math.Max(1, epochs), LearningRate = lr };
        var trainReport = _model.Train(opts);
        _model.ReplaceBuffer(_corpus);   // the mind's own corpus stays

        var after = Parity(contexts);
        return new DepthDistillationReport(
            _teacherLoop, _studentLoop, synthetic.Count, contexts.Count,
            before.Agreement, after.Agreement, before.Prob, after.Prob,
            opts.Epochs, trainReport.FinalLoss,
            (DateTime.UtcNow - start).TotalSeconds);
    }

    private List<string> SampleContexts()
    {
        var outList = new List<string>();
        foreach (var s in _corpus)
        {
            var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int k = 1; k < Math.Max(1, words.Length); k++)
                outList.Add(string.Join(' ', words[..k]));
        }
        if (outList.Count == 0) outList.Add("");
        return outList.Take(EvalContexts * 2).ToList();
    }

    private List<string> TeacherSentences(List<string> contexts)
    {
        _model.SetConfig(_model.Config with { Loop = _teacherLoop });
        var outList = new List<string>();
        foreach (var ctx in contexts)
        {
            var text = ctx;
            for (int i = 0; i < GenTokens; i++)
            {
                var preds = _model.PredictNext(text, 1);
                if (preds.Count == 0) break;
                text = $"{text} {preds[0].Token}".Trim();
            }
            if (!string.IsNullOrWhiteSpace(text) && text != ctx) outList.Add(text);
        }
        return outList;
    }

    private (double Agreement, double Prob) Parity(List<string> contexts)
    {
        _model.SetConfig(_model.Config with { Loop = _teacherLoop });
        var teacher = contexts.Select(c =>
            _model.PredictNext(c, 1).FirstOrDefault()).ToList();
        _model.SetConfig(_model.Config with { Loop = _studentLoop });
        var student = contexts.Select(c => _model.PredictNext(c, 5)).ToList();
        int agree = 0, seen = 0;
        double probSum = 0.0;
        for (int i = 0; i < contexts.Count; i++)
        {
            if (teacher[i] is null) continue;
            seen++;
            var choice = teacher[i]!.Token;
            if (student[i].Count > 0 && student[i][0].Token == choice) agree++;
            probSum += student[i].Where(p => p.Token == choice)
                .Sum(p => p.Probability);
        }
        return seen == 0 ? (0.0, 0.0) : ((double)agree / seen, probSum / seen);
    }
}
