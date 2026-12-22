namespace Cognify.Learning;

/// <summary>
/// How one deep-training run should go — the knobs of the training loop:
/// how many epochs, the learning rate (with per-epoch decay), when to stop
/// early (on held-out loss when a validation split exists, otherwise on the
/// training loss), whether to roll the weights back to the best epoch, and
/// how training windows are shaped.
/// <code>
/// mind.TrainDeepModel(new TransformerTrainOptions {
///     Epochs = 40, Decay = 0.95, Patience = 4, MinDelta = 1e-4,
///     ValidationLines = heldOut,          // or leave null for an automatic buffer-tail split
///     Progress = (epoch, total, loss) => Console.WriteLine($"epoch {epoch}/{total}: {loss:F3}"),
/// });
/// </code>
/// </summary>
public sealed class TransformerTrainOptions
{
    /// <summary>Epochs planned for this run (at least 1).</summary>
    public int Epochs { get; init; } = 12;

    /// <summary>Learning rate for THIS run; null keeps the model config's rate.</summary>
    public double? LearningRate { get; init; }

    /// <summary>The learning rate is multiplied by this after every epoch (1.0 = constant).</summary>
    public double Decay { get; init; } = 1.0;

    /// <summary>
    /// Linear warmup: the learning rate ramps from 1/WarmupEpochs of the base
    /// rate up to the full base rate over the first N epochs (0 = no warmup).
    /// Adam steps on a fresh model are noisy — warmup keeps the first updates
    /// small while the moments settle, which is most of the value of a schedule
    /// on a tiny run.
    /// </summary>
    public int WarmupEpochs { get; init; } = 0;

    /// <summary>
    /// Cosine decay target as a FRACTION of the base learning rate (1.0 = off,
    /// keep the per-epoch <see cref="Decay"/> path; e.g. 0.1 decays the rate
    /// along half a cosine from the base down to 10% of it across the run —
    /// the modern Llama-family schedule, smoother than multiplicative decay and
    /// better per epoch on small data). Applied after warmup; combined with
    /// <see cref="Decay"/>=1.
    /// </summary>
    public double CosineMinFraction { get; init; } = 1.0;

    /// <summary>An epoch counts as progress when the monitored loss improves by at least this much (nats/token).</summary>
    public double MinDelta { get; init; } = 0.0;

    /// <summary>Consecutive epochs without progress before the run stops early (0 = never stop early).</summary>
    public int Patience { get; init; } = 0;

    /// <summary>
    /// Lines scored (never trained on) after every epoch; early stopping
    /// watches this held-out loss. Pass the lines you deliberately kept out
    /// of training. When null, the run holds out its own tail split (see
    /// <see cref="ValidationFraction"/>) — so every run validates by default.
    /// </summary>
    public IReadOnlyList<string>? ValidationLines { get; init; }

    /// <summary>
    /// Without explicit <see cref="ValidationLines"/>, the share of the
    /// observation buffer's most RECENT items held out of training and used
    /// as validation every epoch (0 disables; a split only forms when the
    /// buffer holds at least 8 items; capped at half the buffer). The held-out
    /// tail is what the model must handle next, which is what validation
    /// should measure. Default 0.15.
    /// </summary>
    public double ValidationFraction { get; init; } = 0.15;

    /// <summary>
    /// Share of training windows forced to the FULL available context length
    /// (the rest sample a uniform length as before). Default 0.5. Uniform
    /// sampling left ~92% of windows shorter than the context on a real
    /// corpus, which is why a trained model could not bridge a chat cue to
    /// its answer — the 10–13 token user → thought → answer arc was almost
    /// never inside a training window. Dialogue arcs need full-length windows
    /// to be learned.
    /// </summary>
    public double WindowLengthBias { get; init; } = 0.5;

    /// <summary>
    /// Roll the weights back to the best monitored epoch before returning
    /// (default on) — the caller asked for a MODEL, not a training-loss
    /// number. Off keeps the last epoch's weights.
    /// </summary>
    public bool RestoreBest { get; init; } = true;

    /// <summary>
    /// How many copies of each dialogue-arc boundary window (the
    /// assistant → answer, <c>&lt;/think&gt;</c> → answer and answer →
    /// <c>&lt;eos&gt;</c> transitions, in both the first-message and
    /// mid-conversation layouts) join the epoch's window set. Default 2 —
    /// these transitions are the whole point of chat training and a uniform
    /// window sample ends on one only ~5% of the time. Plain corpora have no
    /// dialogues, so this adds nothing for them.
    /// </summary>
    public int BoundaryWindowCopies { get; init; } = 2;

    /// <summary>
    /// EXTRA window copies for the THINK-CLOSE decision
    /// (<c>&lt;/think&gt;</c> → the answer's first word) on top of
    /// <see cref="BoundaryWindowCopies"/>. This is the transition a tiny
    /// model most often gets wrong — the rambling failure mode is the
    /// answer position sampling thought-pool words instead of the answer —
    /// so a chat-trained run should overweight it (2–4 extra copies).
    /// Default 0 (plain corpora and non-chat runs are unaffected).
    /// </summary>
    public int ThinkCloseCopies { get; init; } = 0;

    /// <summary>
    /// EXTRA window copies for the ANSWER-CLOSE decision (the answer's last
    /// token → <c>&lt;eos&gt;</c>) — teaching the model to STOP after the
    /// answer. Without it the served model keeps generating past a perfectly
    /// good reply ("hello there mira with goodbye…"). Default 0.
    /// </summary>
    public int AnswerCloseCopies { get; init; } = 0;

    /// <summary>
    /// Data augmentation: for every plain sentence in the training buffer,
    /// this many AUGMENTED variants also join the stream (0 = off, the
    /// default). Each copy applies one method from
    /// <see cref="Cognify.Learning.CorpusAugmenter"/> — synonym replacement
    /// (through <see cref="Synonyms"/>), noise injection (typos, dropped or
    /// duplicated characters, word dropout) or span masking (a word becomes
    /// <c>&lt;unk&gt;</c>, a denoising target). Dialogue fragments (the
    /// trained chat arcs) are never augmented — their token layout is
    /// deployment-exact.
    /// </summary>
    public int AugmentationCopies { get; init; } = 0;

    /// <summary>
    /// The synonym table the augmentation's replacement method draws from
    /// (word → synonym, e.g. "hi" → "hello"). Fed automatically from the
    /// mind's <c>#synonym a = b</c> corpus directives; pass your own to
    /// override. Pairs are applied in BOTH directions.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Synonyms { get; init; }

    /// <summary>
    /// Label smoothing ε for the training loss (0 = off, the default): the
    /// one-hot target becomes (1−ε)·one-hot + ε/vocab, which stops a tiny
    /// model from driving confidence to 1 on few-shot tokens and improves
    /// the eos/answer CALIBRATION the chat protocol depends on. Validation
    /// always scores the true cross-entropy, never the smoothed loss.
    /// </summary>
    public double LabelSmoothing { get; init; } = 0.0;

    /// <summary>
    /// EXTRA window copies for every window containing a RECENTLY-TAUGHT
    /// word (a word added to the vocabulary since the last training run —
    /// by <c>#vocab</c>, <c>#synonym</c> or dialogue observation). This is
    /// the fast-word-learning lever: a tiny corpus teaches a word once, and
    /// without focus copies its windows are a rounding error of the epoch
    /// sample. 2–4 copies give the new word's embedding dedicated gradient
    /// steps. Default 0.
    /// </summary>
    public int FocusNewWordCopies { get; init; } = 0;

    /// <summary>Fired after each epoch: (epoch, epochs planned, loss). The
    /// loss is the training-pass mean; the report's
    /// <see cref="TransformerTrainingReport.ValidationLosses"/> carries the
    /// held-out number per epoch.</summary>
    public Action<int, int, double>? Progress { get; init; }

    /// <summary>A run of the given length with everything else default.</summary>
    public static TransformerTrainOptions For(int epochs) => new() { Epochs = Math.Max(1, epochs) };
}
