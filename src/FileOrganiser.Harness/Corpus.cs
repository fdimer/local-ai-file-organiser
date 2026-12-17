using FileOrganiser.Core.Analysis;
using FileOrganiser.Core.Embedding;
using FileOrganiser.Core.Scanning;

namespace FileOrganiser.Harness;

/// <summary>One document whose correct group is known.</summary>
/// <param name="Topic">The correct group, or "-" when it belongs to none.</param>
public sealed record Labelled(string Topic, string FileName, string Text, float[] Vector);

/// <summary>A collection to group, with the correct answer.</summary>
public sealed record Scenario(string Name, IReadOnlyList<Labelled> Documents);

/// <summary>Loads the synthetic test documents, running them through the real pipeline.</summary>
public static class Corpus
{
    /// <summary>
    /// Three collections from one set: many topics with the divisible one kept small (one
    /// group expected), the divisible topic dominant (two expected), and only that topic.
    /// </summary>
    public static IReadOnlyList<Scenario> Load(string set, TextEmbedder embedder, string workFolder)
    {
        var all = Read(set, embedder, workFolder);
        var divisible = all.Where(d => d.Topic.Contains('/')).ToList();
        var others = all.Except(divisible).ToList();
        var parent = divisible[0].Topic.Split('/')[0];

        var few = divisible.GroupBy(d => d.Topic).SelectMany(g => g.Take(4)).Select(d => d with { Topic = parent });
        var companion = others.GroupBy(d => d.Topic).First(g => g.Key != "-");

        return
        [
            new($"{parent} is one topic of many", [.. others, .. few]),
            new($"{parent} dominates", [.. divisible, .. companion]),
            new($"only {parent}", divisible),
        ];
    }

    private static List<Labelled> Read(string set, TextEmbedder embedder, string workFolder)
    {
        var lines = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Corpus", set + ".txt"))
            .Where(l => l.Length > 0 && l[0] != '#')
            .Select(l => l.Split('|', 3))
            .ToDictionary(p => p[1], p => (Topic: p[0], Text: p[2]));

        TestFolder.CreateFrom(workFolder, lines.Select(l => (l.Key, l.Value.Text)));
        var analyser = new TextAnalyser(embedder);
        var scan = Scanner.Scan(new ScanOptions(workFolder));
        var found = new Dictionary<string, Labelled>();
        foreach (var file in scan.Files)
        {
            var signals = analyser.Analyse(file).ToList();
            found[file.Name] = new Labelled(
                lines[file.Name].Topic,
                file.Name,
                signals.OfType<TextSignal>().Single().Text,
                signals.OfType<VectorSignal>().Single(s => s.Name == "text-vector").Values);
        }
        return lines.Keys.Select(k => found[k]).ToList();
    }
}
