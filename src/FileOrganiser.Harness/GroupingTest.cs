using FileOrganiser.Core.Embedding;
using FileOrganiser.Core.Grouping;

namespace FileOrganiser.Harness;

/// <summary>Measures proposed groups against known answers and against sorting by extension.</summary>
public static class GroupingTest
{
    /// <param name="Precision">Of the pairs of files put together, the share that belong together.</param>
    /// <param name="Recall">Of the pairs that belong together, the share put together.</param>
    public sealed record Score(double Precision, double Recall)
    {
        public double F1 => Precision + Recall > 0 ? 2 * Precision * Recall / (Precision + Recall) : 0;
    }

    public static int Measure(string set, bool showTree)
    {
        if (EmbeddingTest.FindModel() is not { } model)
        {
            Console.WriteLine("Model files not found. See HANDOVER.md.");
            return 1;
        }

        using var embedder = new TextEmbedder(model);
        foreach (var scenario in Load(set, embedder, model))
        {
            var documents = scenario.Documents;
            Console.WriteLine($"\n== {set}: {scenario.Name} ({documents.Count} files, " +
                              $"{documents.Select(d => d.Topic).Where(t => t != "-").Distinct().Count()} topics)");
            if (showTree)
                Show(ClusterTree.Build(ClusterTree.Distances(documents.Select(d => d.Vector).ToList())), 0, scenario);

            var (proposal, score, baseline) = Evaluate(scenario);
            Console.WriteLine("                  precision  recall    F1   groups");
            Console.WriteLine($"  by meaning          {score.Precision,5:0.00}   {score.Recall,5:0.00} {score.F1,5:0.00}   {proposal.Groups.Count,6}");
            Console.WriteLine($"  by extension        {baseline.Precision,5:0.00}   {baseline.Recall,5:0.00} {baseline.F1,5:0.00}   {documents.GroupBy(Extension).Count(),6}");

            Console.WriteLine($"  groups that survive adding two files: {Survival(documents.Select(d => d.Vector).ToList()):0%}");

            var flat = proposal.Groups.Select(g => new TreeGroup(g, [])).ToList();
            var tree = GroupTree.Build(documents.Select(d => d.Vector).ToList());
            Console.WriteLine("  as a tree          found    real   groups");
            foreach (var (name, groups) in new[] { ("flat", flat), ("several levels", tree.All().ToList()) })
            {
                var (found, real) = TreeScore(documents, groups);
                Console.WriteLine($"    {name,-15} {found,5:0.00}   {real,5:0.00}   {groups.Count,6}");
            }
            ShowGroups(tree.Groups, 2, documents);
            Console.WriteLine($"    {Mix(tree.Ungrouped, documents)}  (in no group)\n");

            var names = GroupNamer.Name(
                proposal.Groups,
                documents.Select(d => d.Text).ToList(),
                documents.Select(d => d.Vector).ToList(),
                embedder.Embed);
            for (var g = 0; g < names.Count; g++)
                Console.WriteLine($"    {names[g],-30} {Mix(proposal.Groups[g], documents)}");
            Console.WriteLine($"    {"(no suggestion)",-30} {Mix(proposal.Ungrouped, documents)}");
        }
        return 0;
    }

    public static void Check(Action<string, bool> check)
    {
        static IEnumerable<int> Range(int start, int count) => Enumerable.Range(start, count);

        check("no files give no groups", Grouper.Group([]) is { Groups.Count: 0, Ungrouped.Count: 0 });

        var three = Grouper.Group(Clouds(0.5, 20, 12, 8));
        check("three clear topics give three groups, largest first",
            three.Groups.Count == 3 && three.Groups[0].SequenceEqual(Range(0, 20))
            && three.Groups[1].SequenceEqual(Range(20, 12)) && three.Groups[2].SequenceEqual(Range(32, 8)));

        check("files with nothing in common give no groups",
            Grouper.Group(Clouds(0.5, Enumerable.Repeat(1, 30).ToArray())).Groups.Count == 0);
        check("files that are all alike give no groups", Grouper.Group(Clouds(0.5, 30)).Groups.Count == 0);

        var stray = Grouper.Group(Clouds(0.5, 10, 10, 1));
        check("a file unlike the rest gets no suggestion",
            stray.Groups.Count == 2 && stray.Ungrouped.SequenceEqual([20]));

        check("no files give an empty tree", GroupTree.Build([]) is { Groups.Count: 0, Ungrouped.Count: 0 });
        var clouds = GroupTree.Build(Clouds(0.5, 20, 12, 8));
        check("three clear topics give three groups at the top of the tree",
            clouds.Groups.Select(g => g.Items.Count).SequenceEqual([20, 12, 8]) && clouds.Ungrouped.Count == 0);
        check("files with nothing in common give an empty tree",
            GroupTree.Build(Clouds(0.5, Enumerable.Repeat(1, 30).ToArray())).Groups.Count == 0);

        if (EmbeddingTest.FindModel() is not { } model) return;
        using var embedder = new TextEmbedder(model);
        var scenarios = Load("development", embedder, model);
        var results = scenarios.Select(Evaluate).ToList();
        check("a divisible topic stays whole when it is one of many", results[0].Proposal.Groups.Count == 6);
        check("the same topic is divided when it holds the majority", results[1].Proposal.Groups.Count == 3);
        var everything = scenarios[0].Documents;
        check("no group at the top mixes three unrelated topics",
            GroupTree.Build(everything.Select(d => d.Vector).ToList()).Groups.All(g =>
                g.Items.Select(i => everything[i].Topic).Where(t => t != "-").GroupBy(t => t).Count(t => t.Count() >= 3) < 3));
        var dominated = scenarios[1].Documents;
        var levels = GroupTree.Build(dominated.Select(d => d.Vector).ToList());
        check("every file appears once in the tree or outside it",
            levels.All().SelectMany(g => g.Loose).Concat(levels.Ungrouped).Order()
                .SequenceEqual(Enumerable.Range(0, dominated.Count)));
        check("the parts of a topic that dominates are groups of their own",
            new[] { "music/scores", "music/books" }.All(topic => levels.All().Any(g =>
                g.Items.Count >= 8 && g.Items.All(i => dominated[i].Topic == topic))));
        check("groups can have smaller groups inside them",
            levels.All().Any(g => g.Children.Count > 0 && g.Children.All(c => c.Items.All(g.Items.Contains))));
        check("groups survive when two files are added",
            scenarios.All(s => Survival(s.Documents.Select(d => d.Vector).ToList()) > 0.8));
        check("every collection scores far above sorting by extension",
            results.All(r => r.Score.F1 > r.Baseline.F1 + 0.3 && r.Score.Precision > 0.85));
    }

    /// <summary>Made-up vectors in clouds of the given sizes, the same on every run.</summary>
    private static List<float[]> Clouds(double spread, params int[] sizes)
    {
        const int dimensions = 384;
        var random = new Random(1);
        double[] Direction()
        {
            var v = Enumerable.Range(0, dimensions).Select(_ => random.NextDouble() - 0.5).ToArray();
            var length = Math.Sqrt(v.Sum(x => x * x));
            return v.Select(x => x / length).ToArray();
        }

        var vectors = new List<float[]>();
        foreach (var size in sizes)
        {
            var centre = Direction();
            for (var i = 0; i < size; i++)
            {
                var v = centre.Zip(Direction(), (c, d) => c + spread * d).ToArray();
                var length = Math.Sqrt(v.Sum(x => x * x));
                vectors.Add(v.Select(x => (float)(x / length)).ToArray());
            }
        }
        return vectors;
    }

    public static void Speed()
    {
        foreach (var each in new[] { 50, 150, 250 })
        {
            var vectors = Clouds(1, Enumerable.Repeat(each, 20).ToArray());
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var groups = Grouper.Group(vectors).Groups.Count;
            Console.WriteLine($"Grouping {vectors.Count} files: {timer.Elapsed.TotalSeconds:0.0} s, {groups} groups found of 20");
            timer.Restart();
            var tree = GroupTree.Build(vectors);
            Console.WriteLine($"  as a tree: {timer.Elapsed.TotalSeconds:0.0} s, {tree.Groups.Count} at the top, {tree.All().Count()} in all");
        }
    }

    public static (Grouping Proposal, Score Score, Score Baseline) Evaluate(Scenario scenario)
    {
        var documents = scenario.Documents;
        var proposal = Grouper.Group(documents.Select(d => d.Vector).ToList());

        // Files without a suggestion, and files that truly fit nowhere, each count as alone.
        var group = Enumerable.Range(0, documents.Count).Select(i => -1 - i).ToArray();
        for (var g = 0; g < proposal.Groups.Count; g++)
            foreach (var i in proposal.Groups[g])
                group[i] = g;

        var extensions = documents.Select(Extension).Distinct().ToList();
        return (proposal,
            Pairs(documents, group),
            Pairs(documents, documents.Select(d => extensions.IndexOf(Extension(d))).ToArray()));
    }

    /// <summary>
    /// Scores groups that may lie inside each other. Found: for each true topic, how closely
    /// the best matching group agrees with it (files shared, over files in either), averaged.
    /// Real: the share of groups that agree at least half with some true topic.
    /// </summary>
    public static (double Found, double Real) TreeScore(IReadOnlyList<Labelled> documents, IReadOnlyList<TreeGroup> groups)
    {
        static double Agreement(HashSet<int> a, HashSet<int> b)
        {
            var shared = a.Count(b.Contains);
            return (double)shared / (a.Count + b.Count - shared);
        }

        // A topic a/b counts twice: once as a, with everything in a, and once as b.
        var topics = documents.SelectMany(d => new[] { d.Topic, d.Topic.Split('/')[0] }).Distinct().Where(t => t != "-")
            .Select(t => Enumerable.Range(0, documents.Count)
                .Where(i => documents[i].Topic == t || documents[i].Topic.Split('/')[0] == t).ToHashSet())
            .Where(t => t.Count >= 3 && t.Count < documents.Count)
            .ToList();
        var sets = groups.Select(g => g.Items.ToHashSet()).ToList();
        return (
            topics.Average(t => sets.Select(s => Agreement(t, s)).DefaultIfEmpty(0).Max()),
            sets.Count == 0 ? 1 : sets.Average(s => topics.Max(t => Agreement(t, s)) >= 0.5 ? 1.0 : 0));
    }

    private static void ShowGroups(IReadOnlyList<TreeGroup> groups, int depth, IReadOnlyList<Labelled> documents)
    {
        foreach (var group in groups)
        {
            Console.WriteLine($"{new string(' ', depth * 2)}{Mix(group.Items, documents)}");
            ShowGroups(group.Children, depth + 1, documents);
        }
    }

    /// <summary>
    /// How well groups hold when files are added: two files chosen at random are held back,
    /// the rest grouped, and then all grouped. A group survives when some group afterwards
    /// shares at least half of the two groups' combined files with it. Over 20 trials.
    /// </summary>
    public static double Survival(IReadOnlyList<float[]> vectors)
    {
        const int trials = 20;
        int groups = 0, survived = 0;
        for (var trial = 0; trial < trials; trial++)
        {
            var order = Enumerable.Range(0, vectors.Count).ToArray();
            new Random(trial + 1).Shuffle(order);
            var all = order.Select(i => vectors[i]).ToList();
            var fewer = all.Count - 2;
            var after = Grouper.Group(all).Groups.Select(g => g.Where(i => i < fewer).ToHashSet()).ToList();
            foreach (var group in Grouper.Group(all.Take(fewer).ToList()).Groups)
            {
                groups++;
                if (after.Any(a => group.Count(a.Contains) is var shared && shared * 2 >= a.Count + group.Count - shared))
                    survived++;
            }
        }
        return groups > 0 ? (double)survived / groups : 1;
    }

    /// <summary>Loads a document set through a temporary folder, which is removed afterwards.</summary>
    public static IReadOnlyList<Scenario> Load(string set, TextEmbedder embedder, string model)
    {
        var work = Path.GetFullPath(Path.Combine(model, "..", "..", "testdata", "corpus-" + Guid.NewGuid().ToString("N")));
        try { return Corpus.Load(set, embedder, work); }
        finally { if (Directory.Exists(work)) Directory.Delete(work, true); }
    }

    private static Score Pairs(IReadOnlyList<Labelled> documents, int[] group)
    {
        int together = 0, belong = 0, both = 0;
        for (var i = 0; i < documents.Count; i++)
            for (var j = i + 1; j < documents.Count; j++)
            {
                var same = group[i] == group[j];
                var should = documents[i].Topic != "-" && documents[i].Topic == documents[j].Topic;
                if (same) together++;
                if (should) belong++;
                if (same && should) both++;
            }
        return new Score(together > 0 ? (double)both / together : 1, belong > 0 ? (double)both / belong : 1);
    }

    private static string Extension(Labelled document) => Path.GetExtension(document.FileName);

    private static string Mix(IReadOnlyList<int> items, IReadOnlyList<Labelled> documents) =>
        items.Count == 0 ? "none" : string.Join(", ", items
            .GroupBy(i => documents[i].Topic)
            .OrderByDescending(g => g.Count())
            .Select(g => $"{(g.Key == "-" ? "fits nowhere" : g.Key)} {g.Count()}"));

    private static void Show(ClusterNode node, int depth, Scenario s)
    {
        if (node.Items.Count < 3) return;
        Console.WriteLine($"  {new string(' ', depth * 2)}{node.Separation:0.000}  {Mix(node.Items, s.Documents)}");
        Show(node.Left!, depth + 1, s);
        Show(node.Right!, depth + 1, s);
    }
}
