using Microsoft.ML.OnnxRuntime;
using FileOrganiser.Core.Extraction;
using Microsoft.ML.Tokenizers;

namespace FileOrganiser.Core.Embedding;

/// <summary>
/// Stage 3 of the pipeline: turns text into a vector, so that texts about similar
/// things get vectors that point in similar directions. The model is frozen; nothing
/// is trained here. It runs on the CPU and reads its files from disk only.
///
/// Written for bge-small-en-v1.5: a BERT model with a lower-cased WordPiece
/// vocabulary, whose sentence vector is the output at the first ([CLS]) token.
/// </summary>
public sealed class TextEmbedder : IDisposable
{
    /// <summary>The most tokens the model reads at once, including the two markers around the text.</summary>
    public const int MaxTokens = 512;

    private const int MaxTextTokens = MaxTokens - 2;

    private readonly InferenceSession _session;
    private readonly BertTokenizer _tokenizer;
    private readonly int _maxPieces;

    /// <param name="modelFolder">Folder holding model.onnx and vocab.txt.</param>
    /// <param name="maxPieces">
    /// Long texts are embedded in pieces. This caps how many, spread evenly over the
    /// text, so one very long document cannot hold up a whole scan.
    /// </param>
    public TextEmbedder(string modelFolder, int maxPieces = 8)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPieces, 1);
        _maxPieces = maxPieces;

        // ONNX Runtime's Windows builds emit diagnostic events to Windows unless told not to.
        OrtEnv.Instance().DisableTelemetryEvents();

        _tokenizer = BertTokenizer.Create(
            Path.Combine(modelFolder, "vocab.txt"),
            // The model was trained on lower-case text with accents removed.
            new BertOptions { LowerCaseBeforeTokenization = true, RemoveNonSpacingMarks = true });
        using var options = new SessionOptions();
        _session = new InferenceSession(Path.Combine(modelFolder, "model.onnx"), options);
    }

    /// <summary>True when the folder holds the files the embedder needs.</summary>
    public static bool IsModelFolder(string folder) =>
        File.Exists(Path.Combine(folder, "model.onnx")) && File.Exists(Path.Combine(folder, "vocab.txt"));

    /// <summary>
    /// The vector for a text, with length 1, or null when the text has no tokens.
    /// Text longer than the model can read is split into pieces and their vectors averaged.
    /// </summary>
    public float[]? Embed(string text) => Embed(text, _maxPieces);

    /// <param name="maxPieces">Read at most this many pieces, for a quicker and rougher vector.</param>
    public float[]? Embed(string text, int maxPieces)
    {
        var tokens = Tokenise(text);
        if (tokens.Count == 0)
            return null;

        double[]? sum = null;
        foreach (var (start, length) in Pieces(tokens.Count, maxPieces))
        {
            var vector = Run(tokens, start, length);
            sum ??= new double[vector.Length];
            // A short last piece says less about the document, so it counts for less.
            for (var i = 0; i < vector.Length; i++)
                sum[i] += vector[i] * (double)length;
        }
        return Normalise(sum!);
    }

    /// <summary>The token numbers of a text, without the markers the model needs around it.</summary>
    public IReadOnlyList<int> Tokenise(string text) =>
        _tokenizer.EncodeToIds(TextCleaner.Clean(text), addSpecialTokens: false);

    /// <summary>
    /// How alike two vectors of length 1 are: 1 for the same direction, 0 for unrelated.
    /// This is the cosine of the angle between them.
    /// </summary>
    public static double Similarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length)
            throw new ArgumentException("The vectors have different lengths.");
        double sum = 0;
        for (var i = 0; i < a.Length; i++)
            sum += (double)a[i] * b[i];
        return sum;
    }

    /// <summary>Splits a token count into pieces the model can read, at most maxPieces, spread evenly.</summary>
    public static IReadOnlyList<(int Start, int Length)> Pieces(int tokenCount, int maxPieces)
    {
        var all = new List<(int Start, int Length)>();
        for (var start = 0; start < tokenCount; start += MaxTextTokens)
            all.Add((start, Math.Min(MaxTextTokens, tokenCount - start)));

        if (all.Count <= maxPieces) return all;
        if (maxPieces == 1) return [all[0]];
        return Enumerable.Range(0, maxPieces)
            .Select(i => all[(int)((long)i * (all.Count - 1) / (maxPieces - 1))])
            .ToList();
    }

    private float[] Run(IReadOnlyList<int> tokens, int start, int length)
    {
        var size = length + 2;
        var ids = new long[size];
        var mask = new long[size];
        ids[0] = _tokenizer.ClassificationTokenId;
        for (var i = 0; i < length; i++)
            ids[i + 1] = tokens[start + i];
        ids[size - 1] = _tokenizer.SeparatorTokenId;
        Array.Fill(mask, 1);

        long[] shape = [1, size];
        using var idsValue = OrtValue.CreateTensorValueFromMemory(ids, shape);
        using var maskValue = OrtValue.CreateTensorValueFromMemory(mask, shape);
        using var typesValue = OrtValue.CreateTensorValueFromMemory(new long[size], shape);
        var inputs = new Dictionary<string, OrtValue>
        {
            ["input_ids"] = idsValue,
            ["attention_mask"] = maskValue,
            ["token_type_ids"] = typesValue,
        };

        using var runOptions = new RunOptions();
        using var outputs = _session.Run(runOptions, inputs, ["last_hidden_state"]);

        // The output is [1, tokens, dimensions]; the first token's row is the sentence vector.
        var dimensions = (int)outputs[0].GetTensorTypeAndShape().Shape[2];
        var first = outputs[0].GetTensorDataAsSpan<float>()[..dimensions];
        var wide = new double[dimensions];
        for (var i = 0; i < dimensions; i++)
            wide[i] = first[i];
        return Normalise(wide);
    }

    private static float[] Normalise(double[] vector)
    {
        var length = Math.Sqrt(vector.Sum(v => v * v));
        return vector.Select(v => (float)(length > 0 ? v / length : 0)).ToArray();
    }

    public void Dispose() => _session.Dispose();
}
