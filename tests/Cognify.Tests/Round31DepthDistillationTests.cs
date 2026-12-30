// Round 31: Depth Distillation on the loop transformer.
using Cognify.Core;
using Cognify.Learning;
using Cognify.Learning.Deep;
using Xunit;

namespace Cognify.Tests;

public class Round31DepthDistillationTests
{
    private static readonly string[] Corpus =
    {
        "the cat sat on the mat", "the dog ran in the park",
        "a bird flew over the sea", "the cat ran in the garden",
        "the dog sat on the rug", "a bird sat on the tree",
        "the cat ran to the park", "the dog flew over the roof",
        "a cat and a dog sat", "the bird and the cat ran",
    };

    private static TransformerLM NewModel()
    {
        var m = new TransformerLM(new TransformerConfig
        { Dim = 16, Heads = 2, Layers = 1, Loop = 4, ContextLen = 12 });
        foreach (var s in Corpus) m.Observe(s);
        m.Train(6);
        return m;
    }

    // ------------------------------------------------------------- validation
    [Fact]
    public void Distiller_rejects_bad_depths()
    {
        var model = NewModel();
        Assert.Throws<ArgumentException>(() =>
            new DepthDistiller(model, Corpus, teacherLoop: 9, studentLoop: 2));
        Assert.Throws<ArgumentException>(() =>
            new DepthDistiller(model, Corpus, teacherLoop: 2, studentLoop: 2));
        Assert.Throws<ArgumentException>(() =>
            new DepthDistiller(model, Corpus, teacherLoop: 2, studentLoop: 4));
        Assert.Throws<ArgumentNullException>(() =>
            new DepthDistiller(model, null!, 4, 2));
        Assert.Throws<ArgumentNullException>(() =>
            new DepthDistiller(null!, Corpus, 4, 2));
    }

    // ------------------------------------------------------------- distillation
    [Fact]
    public void Distill_compresses_depth_and_improves_parity()
    {
        var model = NewModel();
        var report = new DepthDistiller(model, Corpus, 4, 2).Distill(2);
        Assert.Equal(4, report.TeacherLoop);
        Assert.Equal(2, report.StudentLoop);
        Assert.Equal(2, model.Config.Loop);   // the model STAYS at the cheap depth
        Assert.True(report.SyntheticSentences > 0);
        Assert.True(report.ContextsChecked > 0);
        Assert.True(report.ProbTeacherAfter > report.ProbTeacherBefore,
            $"report: {report}");
        Assert.True(report.Improved(), $"improved: {report}");
    }

    [Fact]
    public void Teacher_sentences_carry_teacher_decisions()
    {
        var model = NewModel();
        var d = new DepthDistiller(model, Corpus, 4, 2);
        var contexts = d.GetType()
            .GetMethod("SampleContexts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(d, null) as List<string>;
        var synthetic = d.GetType()
            .GetMethod("TeacherSentences", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(d, new object[] { contexts! }) as List<string>;
        Assert.NotEmpty(synthetic!);
        Assert.All(synthetic!, s => Assert.True(s.Split(' ').Length > 1));
    }

    // ------------------------------------------------------------- modifier hook
    [Fact]
    public void Modifier_queues_and_applies_distillation()
    {
        var mind = MindBuilder.Create("r31")
            .WithTransformer(c => c with { Loop = 4 }).Build();
        foreach (var s in Corpus) mind.NeuralLanguageModel!.Observe(s);
        mind.NeuralLanguageModel!.Train(6);

        var mm = mind.Modify().WithDepthDistillation(Corpus, 4, 2, 2);
        var plan = mm.Describe();
        Assert.Contains("distillation", plan);
        Assert.Contains("loop=4", plan);
        Assert.Contains("loop=2", plan);
        Assert.Equal(4, mind.NeuralLanguageModel.Config.Loop); // describe never applies

        var reports = mm.Apply();
        Assert.Contains(reports, r => r.Contains("distillation: loop 4->2"));
        Assert.Equal(2, mind.NeuralLanguageModel.Config.Loop);
    }

    [Fact]
    public void Modifier_requires_corpus_for_distillation()
    {
        var mind = MindBuilder.Create("r31b").Build();
        Assert.Throws<ArgumentNullException>(() =>
            mind.Modify().WithDepthDistillation(null!));
    }
}
