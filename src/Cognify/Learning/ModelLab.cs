using System.Text.Json;
using Cognify.Core;

namespace Cognify.Learning;

/// <summary>
/// A small task head grafted onto a trained model. Input: the mean of the
/// model's token embeddings for a text (the model's own representation).
/// Output: a softmax over the head's labels. The head trains by plain
/// gradient descent on cross-entropy — an adapter, not a base-weight change,
/// so the underlying language model keeps everything it already learned.
/// </summary>
public sealed class FeatureHead
{
    /// <summary>Creates an untrained head (use <see cref="ModelLab.AttachFeature"/>).</summary>
    public FeatureHead(string name, IReadOnlyList<string> labels, int dim)
    {
        Name = name;
        Labels = labels.ToArray();
        Dim = dim;
        Weights = labels.Select(_ => new double[dim]).ToArray();
        Bias = new double[labels.Count];
    }

    /// <summary>The head's name ("intent", "sentiment", …).</summary>
    public string Name { get; }

    /// <summary>The classes it distinguishes.</summary>
    public string[] Labels { get; }

    /// <summary>Embedding dimension it reads.</summary>
    public int Dim { get; }

    /// <summary>[class][dim] weight matrix.</summary>
    public double[][] Weights { get; set; }

    /// <summary>[class] bias vector.</summary>
    public double[] Bias { get; set; }

    /// <summary>How many samples trained it.</summary>
    public int TrainedOn { get; set; }

    /// <summary>Final training loss (cross-entropy).</summary>
    public double FinalLoss { get; set; }

    /// <summary>Softmax probabilities over the labels for an embedding.</summary>
    public double[] Probabilities(double[] embed)
    {
        var logits = new double[Labels.Length];
        for (int c = 0; c < Labels.Length; c++)
        {
            double sum = Bias[c];
            for (int i = 0; i < Dim && i < embed.Length; i++) sum += Weights[c][i] * embed[i];
            logits[c] = sum;
        }
        double max = logits.Length > 0 ? logits.Max() : 0;
        var exps = logits.Select(v => Math.Exp(v - max)).ToArray();
        double total = exps.Sum();
        return exps.Select(e => total > 0 ? e / total : 0).ToArray();
    }

    /// <summary>Classifies an embedding: (best label, per-label probabilities).</summary>
    public (string Label, Dictionary<string, double> Probabilities) Classify(double[] embed)
    {
        var probs = Probabilities(embed);
        int best = 0;
        for (int i = 1; i < probs.Length; i++) if (probs[i] > probs[best]) best = i;
        var table = new Dictionary<string, double>();
        for (int i = 0; i < Labels.Length; i++) table[Labels[i]] = Math.Round(probs[i], 4);
        return (Labels.Length > 0 ? Labels[best] : "", table);
    }

    /// <summary>Serializes the head (used by checkpoints).</summary>
    public Dictionary<string, object> ToDto() => new()
    {
        ["name"] = Name,
        ["labels"] = Labels,
        ["dim"] = Dim,
        ["weights"] = Weights,
        ["bias"] = Bias,
        ["trainedOn"] = TrainedOn,
        ["finalLoss"] = FinalLoss,
    };

    /// <summary>Rebuilds a head from its DTO.</summary>
    public static FeatureHead FromDto(Dictionary<string, JsonElement> dto)
    {
        var head = new FeatureHead(
            dto["name"].GetString() ?? "head",
            dto["labels"].EnumerateArray().Select(l => l.GetString() ?? "").ToArray(),
            dto["dim"].GetInt32());
        head.Weights = dto["weights"].EnumerateArray()
            .Select(row => row.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
        head.Bias = dto["bias"].EnumerateArray().Select(v => v.GetDouble()).ToArray();
        head.TrainedOn = dto.TryGetValue("trainedOn", out var t) ? t.GetInt32() : 0;
        head.FinalLoss = dto.TryGetValue("finalLoss", out var l) ? l.GetDouble() : 0;
        return head;
    }
}

/// <summary>Summary of one fine-tuning pass.</summary>
public sealed record FineTuneReport(int Epochs, double InitialLoss, double FinalLoss,
    double LearningRate, int Samples, bool Improved)
{
    /// <inheritdoc />
    public override string ToString() =>
        $"fine-tune: {Epochs} epoch(s) at lr {LearningRate:0.##e0}, " +
        $"loss {InitialLoss:0.###} -> {FinalLoss:0.###} {(Improved ? "improved" : "no gain")}";
}

/// <summary>
/// The model workshop: trains existing models, fine-tunes them, attaches
/// new feature heads, snapshots weights into a byte-addressable
/// <see cref="WeightStore"/>, and checkpoints everything (architecture +
/// weights + feature heads + byte weights) into one JSON file that restores
/// its own model.
/// </summary>
public sealed class ModelLab
{
    private readonly Dictionary<string, FeatureHead> _features = new();

    /// <summary>Creates a lab around an existing model, or a fresh one.</summary>
    public ModelLab(TransformerLM? model = null, TransformerConfig? config = null)
    {
        Model = model ?? new TransformerLM(config ?? new TransformerConfig());
    }

    /// <summary>The model under work.</summary>
    public TransformerLM Model { get; private set; }

    /// <summary>Attached feature-head names.</summary>
    public IReadOnlyList<string> Features => _features.Keys.ToList();

    /// <summary>Quick stats about the model and its heads.</summary>
    public Dictionary<string, object> Stats() => new()
    {
        ["vocabulary"] = Model.VocabularySize,
        ["epochsTrained"] = Model.EpochsTrained,
        ["lastLoss"] = Model.LastLoss,
        ["featureHeads"] = _features.ToDictionary(kv => kv.Key, kv => kv.Value.Labels.ToList()),
    };

    // ------------------------------------------------------------------ train
    /// <summary>Feeds the texts to the model's buffer and runs a training pass.</summary>
    public TransformerTrainingReport Train(IEnumerable<string> texts, TransformerTrainOptions? options = null)
    {
        foreach (var text in texts) Model.Observe(text);
        return Model.Train(options ?? new TransformerTrainOptions());
    }

    /// <summary>
    /// Continues training a TRAINED model at a reduced learning rate: the
    /// optimizer resets (the embedding table may have grown), the learning
    /// rate is <c>Config.LearningRate × lrScale</c>, and early stopping
    /// kicks in after 2 stagnant epochs so a few new sentences cannot drag
    /// the base weights far away.
    /// </summary>
    public FineTuneReport FineTune(IEnumerable<string> texts, int epochs = 2,
        double lrScale = 0.3, double decay = 0.95)
    {
        bool wasTrained = Model.IsTrained;
        double initial = Model.LastLoss;
        foreach (var text in texts) Model.Observe(text);
        double lr = Model.Config.LearningRate * Math.Max(0.01, lrScale);
        var options = new TransformerTrainOptions
        {
            Epochs = Math.Max(1, epochs),
            LearningRate = lr,
            Decay = decay,
            MinDelta = 1e-4,
            Patience = 2,
        };
        var report = Model.Train(options);
        double baseline = wasTrained ? initial : report.InitialLoss;
        return new FineTuneReport(report.Epochs, baseline, report.FinalLoss,
            lr, texts.Count(), report.FinalLoss < baseline);
    }

    /// <summary>Validation loss on held-out lines (train/val discipline).</summary>
    public (double Loss, int Positions) Evaluate(IEnumerable<string> lines)
        => Model.Evaluate(lines.ToList());

    // --------------------------------------------------------------- features
    /// <summary>
    /// Trains a new feature head on the model's embeddings and attaches it.
    /// Calling it again with the same name REPLACES the old head (fine-tuning
    /// a feature is just re-attaching with more samples).
    /// </summary>
    public FeatureHead AttachFeature(string name, IReadOnlyList<string> samples,
        IReadOnlyList<string> labels, int epochs = 300, double learningRate = 0.5, double l2 = 1e-4)
    {
        if (samples.Count != labels.Count)
            throw new ArgumentException("attach_feature: samples and labels must pair up");
        var unique = labels.Distinct().OrderBy(l => l).ToList();
        if (unique.Count < 2)
            throw new ArgumentException("attach_feature: needs at least two distinct labels");
        if (!Model.IsTrained)
            throw new InvalidOperationException("attach_feature: train the model first " +
                "(its embeddings are the head's input)");

        int dim = Model.Config.Dim;
        var labelIndex = unique.Select((l, i) => (l, i)).ToDictionary(p => p.l, p => p.i);
        var head = new FeatureHead(name, unique, dim);
        var embeds = samples.Select(EmbedText).ToArray();
        int n = embeds.Length;
        double prevLoss = double.PositiveInfinity;
        for (int epoch = 0; epoch < Math.Max(1, epochs); epoch++)
        {
            var gradW = unique.Select(_ => new double[dim]).ToArray();
            var gradB = new double[unique.Count];
            double loss = 0;
            for (int s = 0; s < n; s++)
            {
                var probs = head.Probabilities(embeds[s]);
                int y = labelIndex[labels[s]];
                loss -= Math.Log(Math.Max(probs[y], 1e-12));
                for (int c = 0; c < unique.Count; c++)
                {
                    double d = probs[c] - (c == y ? 1.0 : 0.0);
                    gradB[c] += d;
                    for (int i = 0; i < dim; i++) gradW[c][i] += d * embeds[s][i];
                }
            }
            for (int c = 0; c < unique.Count; c++)
            {
                head.Bias[c] -= learningRate * gradB[c] / n;
                for (int i = 0; i < dim; i++)
                    head.Weights[c][i] -= learningRate * (gradW[c][i] / n + l2 * head.Weights[c][i]);
            }
            loss /= n;
            head.FinalLoss = loss;
            if (loss > prevLoss - 1e-6) break;
            prevLoss = loss;
        }
        head.TrainedOn = n;
        _features[name] = head;
        return head;
    }

    /// <summary>Predicts with an attached head: (label, per-label probabilities).</summary>
    public (string Label, Dictionary<string, double> Probabilities) PredictFeature(string name, string text)
    {
        if (!_features.TryGetValue(name, out var head))
            throw new KeyNotFoundException($"no feature head named '{name}' " +
                $"(attached: {string.Join(", ", _features.Keys)})");
        return head.Classify(EmbedText(text));
    }

    /// <summary>Mean of the model's token embeddings — the input every head reads.</summary>
    public double[] EmbedText(string text)
    {
        int dim = Model.Config.Dim;
        var ids = Model.EncodeTextPublic(text ?? "");
        if (ids.Length == 0) return new double[dim];
        var mean = new double[dim];
        int used = 0;
        foreach (var id in ids)
        {
            var row = Model.EmbeddingRow(id);
            if (row is null) continue;
            for (int i = 0; i < dim; i++) mean[i] += row[i];
            used++;
        }
        if (used > 0)
            for (int i = 0; i < dim; i++) mean[i] /= used;
        return mean;
    }

    // --------------------------------------------------------------- weights
    /// <summary>Snapshots the model's weights into a byte-addressable WeightStore:
    /// Set/Add per weight, SetByte/GetByte per byte; write back with ApplyWeights.</summary>
    public WeightStore Weights() => WeightBridge.ModelToWeightStore(Model);

    /// <summary>Writes an edited WeightStore back into the model.</summary>
    public int ApplyWeights(WeightStore store) => WeightBridge.ApplyWeightStore(Model, store);

    /// <summary>Installs (or clears) a per-byte weight table on the model:
    /// specials stay at 0, the 256 byte weights follow, trained merges (if
    /// any) inherit 0.</summary>
    public void SetByteWeights(ByteWeightTable? table)
        => Model.SetByteWeights(table is null ? null : ExpandTable(table));

    /// <summary>The model's current byte-weight table (null when unset).</summary>
    public ByteWeightTable? ByteWeightTable()
    {
        var bias = Model.ByteWeights;
        if (bias is null || bias.Length < 4 + 256) return null;
        var table = new ByteWeightTable();
        for (int b = 0; b < 256; b++) table.Assign(b, bias[4 + b]);
        return table;
    }

    private double[] ExpandTable(ByteWeightTable table)
    {
        var weights = table.ToArray();
        var bias = new double[Model.VocabularySize];
        Array.Copy(weights, 0, bias, 4, Math.Min(weights.Length, bias.Length - 4));
        return bias;
    }

    // ------------------------------------------------------------ checkpoint
    /// <summary>Saves model + feature heads + byte weights to one JSON file.</summary>
    public void Checkpoint(string path)
    {
        var payload = new Dictionary<string, object>
        {
            ["format"] = "cognify-model-lab",
            ["version"] = 1,
            ["model"] = JsonDocument.Parse(Model.Serialize()).RootElement.Clone(),
            ["features"] = _features.ToDictionary(kv => kv.Key, kv => JsonDocument.Parse(
                JsonSerializer.Serialize(kv.Value.ToDto())).RootElement.Clone()),
            ["byteWeights"] = Model.ByteWeights is null ? null : Model.ByteWeights,
        };
        File.WriteAllText(path, JsonSerializer.Serialize(payload));
    }

    /// <summary>Restores a checkpoint; if the lab's current model doesn't
    /// match the checkpoint's architecture, a fresh model is built FROM the
    /// checkpoint's config. Returns true on success.</summary>
    public bool Restore(string path)
    {
        if (!File.Exists(path)) return false;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        if (!root.TryGetProperty("format", out var fmt) || fmt.GetString() != "cognify-model-lab")
            throw new InvalidDataException($"{path}: not a cognify-model-lab checkpoint");
        if (!root.TryGetProperty("model", out var modelJson))
            throw new InvalidDataException($"{path}: checkpoint has no model payload");
        if (!Model.TryRestore(modelJson.GetRawText()))
        {
            // Rebuild from the checkpoint's own architecture.
            var fresh = TransformerLM.FromSnapshot(modelJson.GetRawText());
            if (fresh is null || !fresh.TryRestore(modelJson.GetRawText())) return false;
            Model = fresh;
        }
        _features.Clear();
        if (root.TryGetProperty("features", out var features))
        {
            foreach (var prop in features.EnumerateObject())
            {
                var dto = prop.Value.EnumerateObject()
                    .ToDictionary(p => p.Name, p => p.Value);
                _features[prop.Name] = FeatureHead.FromDto(dto);
            }
        }
        if (root.TryGetProperty("byteWeights", out var byteWeights) &&
            byteWeights.ValueKind == JsonValueKind.Array)
        {
            var bias = byteWeights.EnumerateArray().Select(v => v.GetDouble()).ToArray();
            if (bias.Length == Model.VocabularySize)
                Model.SetByteWeights(bias);
        }
        return true;
    }

    /// <summary>A feature head as named tensors (head.W [classes x dim],
    /// head.b [classes]) — ready for the safetensors exporter.</summary>
    public IReadOnlyList<WeightTensor> ExportFeatureTensors(string name)
    {
        if (!_features.TryGetValue(name, out var head))
            throw new KeyNotFoundException($"no feature head named '{name}'");
        return
        [
            new WeightTensor("head.W", [head.Labels.Length, head.Dim],
                head.Weights.SelectMany(r => r).ToArray()),
            new WeightTensor("head.b", [head.Labels.Length], head.Bias),
        ];
    }
}
