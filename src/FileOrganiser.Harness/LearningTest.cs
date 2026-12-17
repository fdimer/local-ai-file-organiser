using System.Globalization;
using FileOrganiser.Core.Embedding;
using FileOrganiser.Core.Library;

namespace FileOrganiser.Harness;

/// <summary>
/// Measures the learning: a few files of each topic are confirmed, as a user would, and the
/// rest are suggested a group. Compared with sending each file where most confirmed files
/// with its extension went.
/// </summary>
public static class LearningTest
{
    private const int Trials = 30;

    public static int Measure(string set, bool sweep)
    {
        if (EmbeddingTest.FindModel() is not { } model)
        {
            Console.WriteLine("Model files not found. See HANDOVER.md.");
            return 1;
        }
        using var embedder = new TextEmbedder(model);
        var documents = GroupingTest.Load(set, embedder, model)[0].Documents
            .Concat(GroupingTest.Load(set, embedder, model)[1].Documents.Where(d => d.Topic.Contains('/')))
            .GroupBy(d => d.FileName).Select(g => g.Last()).ToList();

        Console.WriteLine($"== {set}: {documents.Count} files, average of {Trials} trials");
        Console.WriteLine("Right: of the files given a suggestion, the share where it was right.");
        Console.WriteLine("Placed: of the files that belong somewhere, the share given the right group.\n");
        Console.WriteLine("  topics confirmed         all           all          one           two");
        Console.WriteLine("  files of each             3             5            5             5");
        Console.WriteLine("                          right  placed  right  placed  right  placed  right  placed");
        Row("by extension", (known, file) => known
            .Where(k => Path.GetExtension(k.FileName) == Path.GetExtension(file.FileName))
            .GroupBy(k => k.Topic).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key, documents);

        if (!sweep)
            Row("learned", new LearnerOptions(), documents);
        else
            foreach (var k in new[] { 1, 3, 5 })
                foreach (var margin in new[] { 0.05, 0.1, 0.15 })
                    foreach (var share in new[] { 0.75, 0.78, 0.8, 0.85 })
                        Row(string.Create(CultureInfo.InvariantCulture, $"k{k} m{margin} s{share}"), new LearnerOptions(k, margin, share), documents);
        return 0;
    }

    public static void Speed()
    {
        var random = new Random(1);
        float[] Vector()
        {
            var v = Enumerable.Range(0, 384).Select(_ => random.NextSingle() - 0.5f).ToArray();
            var length = MathF.Sqrt(v.Sum(x => x * x));
            return v.Select(x => x / length).ToArray();
        }
        var files = Enumerable.Range(0, 5000).Select(_ => Vector()).ToList();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var learner = new Learner(files.Take(2500).Chunk(50).Select((c, i) => new LearnedGroup(i, null, c, [])).ToList(), files);
        foreach (var file in files.Skip(2500)) learner.Suggest(file);
        Console.WriteLine($"Suggesting groups for 2500 files from 2500 confirmed: {timer.Elapsed.TotalSeconds:0.0} s");
    }

    private static void Row(string name, LearnerOptions options, List<Labelled> documents)
    {
        IReadOnlyList<Labelled>? last = null;
        Learner? learner = null;
        Dictionary<string, int> ids = [];
        Row(name, (known, file) =>
        {
            if (!ReferenceEquals(known, last))
                (last, learner) = (known, Teach(known, documents, options, out ids));
            return learner!.Suggest(file.Vector) is { } id ? ids.First(p => p.Value == id).Key : null;
        }, documents);
    }

    /// <summary>A learner that has been given these documents in their correct places.</summary>
    public static Learner Teach(
        IReadOnlyList<Labelled> known, IReadOnlyList<Labelled> documents, LearnerOptions options, out Dictionary<string, int> ids)
    {
        var names = known.SelectMany(d => new[] { d.Topic.Split('/')[0], d.Topic }).Distinct().ToList();
        var number = ids = names.Select((n, i) => (n, i)).ToDictionary(p => p.n, p => p.i);
        return new Learner(names.Select(n => new LearnedGroup(
            number[n],
            n.Contains('/') ? number[n.Split('/')[0]] : null,
            known.Where(d => d.Topic == n).Select(d => d.Vector).ToList(), [])).ToList(), documents.Select(d => d.Vector).ToList(), options);
    }

    private static void Row(string name, Func<IReadOnlyList<Labelled>, Labelled, string?> suggest, List<Labelled> documents)
    {
        Console.Write($"  {name,-22}");
        foreach (var (topics, count) in new[] { (99, 3), (99, 5), (1, 5), (2, 5) })
        {
            double suggested = 0, right = 0, belong = 0;
            for (var trial = 0; trial < Trials; trial++)
            {
                var order = documents.ToArray();
                new Random(trial + 1).Shuffle(order);
                // For files on a topic not confirmed yet, or that fit nowhere, the right answer is none.
                var confirmed = order.Select(d => d.Topic.Split('/')[0]).Distinct().Where(t => t != "-").Take(topics).ToHashSet();
                var known = order.Where(d => confirmed.Contains(d.Topic.Split('/')[0])).GroupBy(d => d.Topic).SelectMany(g => g.Take(count)).ToList();
                foreach (var file in order.Except(known))
                {
                    var answer = suggest(known, file);
                    if (answer is not null) suggested++;
                    if (confirmed.Contains(file.Topic.Split('/')[0])) belong++;
                    // Stopping at the parent of the right group is right, only less exact.
                    if (answer is not null && (answer == file.Topic || answer == file.Topic.Split('/')[0])) right++;
                }
            }
            Console.Write($"  {(suggested > 0 ? right / suggested : 1),5:0.00}   {right / belong,5:0.00}");
        }
        Console.WriteLine();
    }
}
