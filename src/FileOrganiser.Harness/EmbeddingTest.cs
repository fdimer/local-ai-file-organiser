using System.Diagnostics;
using FileOrganiser.Core.Analysis;
using FileOrganiser.Core.Embedding;
using FileOrganiser.Core.Scanning;

namespace FileOrganiser.Harness;

/// <summary>Checks and reports for the embedding stage.</summary>
public static class EmbeddingTest
{
    private const string ModelName = "bge-small-en-v1.5";

    // Sentences that share a topic but no distinctive words, so matching them needs
    // the meaning. None of them appears in the synthetic folder.
    private static readonly (string A, string B)[] Pairs =
    [
        ("The violinist rehearsed the concerto all afternoon.", "She plays cello in a string quartet."),
        ("Whisk the cream until soft peaks form.", "Roast the potatoes with rosemary."),
        ("The accountant lodged the annual return.", "Keep your receipts so you can claim deductions."),
        ("Light bends as it enters the glass prism.", "A magnet moving through a coil induces a current."),
        ("We pitched our tent beside the lake.", "The ferry to the island leaves at noon."),
    ];

    /// <summary>Looks for models/bge-small-en-v1.5 in this folder and the ones above it.</summary>
    public static string? FindModel()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var folder = new DirectoryInfo(start); folder is not null; folder = folder.Parent)
            {
                var candidate = Path.Combine(folder.FullName, "models", ModelName);
                if (TextEmbedder.IsModelFolder(candidate))
                    return candidate;
            }
        return null;
    }

    public static void Check(Action<string, bool> check, ScanResult scan)
    {
        var folder = FindModel();
        check($"the model files are in models/{ModelName}", folder is not null);
        if (folder is null) return;

        using var embedder = new TextEmbedder(folder);

        // Token numbers from the model's published vocabulary.
        check("text is split into the tokens the model was trained on",
            embedder.Tokenise("Hello, World!").SequenceEqual([7592, 1010, 2088, 999]));
        check("accents are removed as the model expects",
            embedder.Tokenise("Café").SequenceEqual(embedder.Tokenise("cafe")));

        var vector = embedder.Embed("The oven is hot.")!;
        check("a vector has 384 numbers and length 1",
            vector.Length == 384 && Math.Abs(TextEmbedder.Similarity(vector, vector) - 1) < 1e-5);
        check("the same text gives the same vector", vector.SequenceEqual(embedder.Embed("The oven is hot.")!));
        check("invalid characters do not stop the embedding",
            embedder.Embed("a sym\uFFFE\r\nphony \uD83D")!.SequenceEqual(embedder.Embed("a symphony")!));
        check("empty text gives no vector", embedder.Embed("  \n ") is null);

        var a = Pairs.Select(p => embedder.Embed(p.A)!).ToList();
        var b = Pairs.Select(p => embedder.Embed(p.B)!).ToList();
        check("each sentence is closest to the one on its own topic",
            Enumerable.Range(0, Pairs.Length).All(i =>
                Enumerable.Range(0, Pairs.Length).MaxBy(j => TextEmbedder.Similarity(a[i], b[j])) == i));

        check("a text that fits is one piece", TextEmbedder.Pieces(510, 8).SequenceEqual([(0, 510)]));
        check("a longer text is split with nothing lost",
            TextEmbedder.Pieces(1100, 8).SequenceEqual([(0, 510), (510, 510), (1020, 80)]));
        var capped = TextEmbedder.Pieces(51_000, 8);
        check("a very long text is sampled from start to end",
            capped.Count == 8 && capped[0].Start == 0 && capped[^1].Start == 50_490 && capped.Distinct().Count() == 8);
        check("a long text is embedded without error",
            embedder.Embed(string.Concat(Enumerable.Repeat("The wave function evolves in time. ", 400)))?.Length == 384);

        var word = scan.Files.First(f => f.Name == "christmas menu.docx");
        var scanned = scan.Files.First(f => f.Name == "scan0001.pdf");
        var analyser = new TextAnalyser(embedder);
        check("the text analyser reports a vector for a document",
            analyser.Analyse(word).OfType<VectorSignal>().Any(s => s is { Name: "text-vector", Values.Length: 384 }));
        check("the text analyser reports no vector for a scan",
            !analyser.Analyse(scanned).OfType<VectorSignal>().Any());
    }

    /// <summary>Embeds the documents in a folder and shows each one's nearest neighbour.</summary>
    public static int Report(string root)
    {
        var scan = Scanner.Scan(new ScanOptions(root));
        if (!scan.Scanned)
        {
            Console.WriteLine($"Not scanned: {scan.Refusal}");
            return 1;
        }
        if (FindModel() is not { } folder)
        {
            Console.WriteLine($"Model files not found. See HANDOVER.md for where models/{ModelName} comes from.");
            return 1;
        }

        var timer = Stopwatch.StartNew();
        using var embedder = new TextEmbedder(folder);
        Console.WriteLine($"Model loaded in {timer.ElapsedMilliseconds} ms");

        timer.Restart();
        var analyser = new TextAnalyser(embedder);
        var documents = scan.Files
            .Select(f => (File: f, Vector: analyser.Analyse(f).OfType<VectorSignal>().FirstOrDefault(s => s.Name == "text-vector")?.Values))
            .Where(d => d.Vector is not null)
            .ToList();
        Console.WriteLine($"Files: {scan.Files.Count}   Embedded: {documents.Count}   Time: {timer.ElapsedMilliseconds} ms\n");

        foreach (var (file, vector) in documents)
        {
            var nearest = documents
                .Where(d => d.File != file)
                .Select(d => (d.File, Score: TextEmbedder.Similarity(vector, d.Vector)))
                .OrderByDescending(d => d.Score)
                .FirstOrDefault();
            if (nearest.File is not null)
                Console.WriteLine($"  {file.RelativePath,-48} {nearest.Score:0.00}  {nearest.File.RelativePath}");
        }
        return 0;
    }

    /// <summary>Times the model on one full-size piece of text, the slowest single step.</summary>
    public static int Speed()
    {
        if (FindModel() is not { } folder)
        {
            Console.WriteLine("Model files not found.");
            return 1;
        }
        using var embedder = new TextEmbedder(folder);
        var text = string.Concat(Enumerable.Repeat("time ", TextEmbedder.MaxTokens - 2));
        embedder.Embed(text);

        var times = new List<double>();
        for (var i = 0; i < 20; i++)
        {
            var timer = Stopwatch.StartNew();
            embedder.Embed(text);
            times.Add(timer.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        Console.WriteLine($"Full piece ({embedder.Tokenise(text).Count} tokens): median {times[10]:0} ms, slowest {times[^1]:0} ms, " +
                          $"{Environment.ProcessorCount} logical processors");
        GroupingTest.Speed();
        LearningTest.Speed();
        return 0;
    }
}
