namespace FileOrganiser.Core.Grouping;

/// <param name="MinGroupSize">A group smaller than this is not worth a folder.</param>
/// <param name="MajorityShare">A group holding more than this share of the files is divided if it can be.</param>
/// <param name="MinSeparation">How clearly two halves must stand apart before a division counts as real.</param>
public sealed record GroupingOptions(
    int MinGroupSize = 3,
    double MajorityShare = 0.5,
    double MinSeparation = 0.1);

/// <param name="Groups">The proposed groups, largest first, as positions in the input.</param>
/// <param name="Ungrouped">Items that fit no group well enough to suggest one.</param>
public sealed record Grouping(IReadOnlyList<IReadOnlyList<int>> Groups, IReadOnlyList<int> Ungrouped);

/// <summary>
/// Stage 4 of the pipeline: decides which files belong together and how finely to divide.
///
/// 1. Build a tree of the whole collection.
/// 2. Cut it at the number of groups that fits best: where files are, on average, most
///    clearly nearer to their own group than to the next nearest (the silhouette).
/// 3. If one group holds a majority of the files, divide it once more, provided its two
///    halves are clearly distinct. One folder holding nearly everything organises nothing.
/// 4. Leave out files that sit nearer to another group, and groups too small to be useful.
///    A wrong suggestion costs trust; a missing one costs nothing.
/// </summary>
public static class Grouper
{
    private const int MaxGroups = 40;

    public static Grouping Group(IReadOnlyList<float[]> vectors, GroupingOptions? options = null)
    {
        options ??= new GroupingOptions();
        var n = vectors.Count;
        if (n < options.MinGroupSize)
            return new Grouping([], Enumerable.Range(0, n).ToList());

        var distance = ClusterTree.Distances(vectors);
        var tree = ClusterTree.Build(distance);

        var cut = BestCut(tree, distance, options);
        cut = cut.SelectMany(node =>
            node.Items.Count > options.MajorityShare * n && CanDivide(node, options)
                ? new[] { node.Left!, node.Right! }
                : [node]).ToList();

        // Nothing divides clearly, so there is nothing useful to propose: a single
        // folder holding every file would only bury them one level deeper.
        if (cut.Count == 1)
            return new Grouping([], Enumerable.Range(0, n).ToList());

        var fit = Silhouettes(cut, distance);
        var groups = new List<IReadOnlyList<int>>();
        var ungrouped = new List<int>();
        foreach (var node in cut)
        {
            var kept = node.Items.Where(i => fit[i] > 0).Order().ToList();
            if (kept.Count >= options.MinGroupSize)
            {
                groups.Add(kept);
                ungrouped.AddRange(node.Items.Except(kept));
            }
            else
            {
                ungrouped.AddRange(node.Items);
            }
        }
        return new Grouping(groups.OrderByDescending(g => g.Count).ToList(), ungrouped.Order().ToList());
    }

    private static bool CanDivide(ClusterNode node, GroupingOptions options) =>
        node.Left is not null && node.Right is not null
        && node.Left.Items.Count >= options.MinGroupSize
        && node.Right.Items.Count >= options.MinGroupSize
        && node.Separation >= options.MinSeparation;

    /// <summary>Tries each number of groups in turn, always dividing the loosest branch next.</summary>
    internal static List<ClusterNode> BestCut(ClusterNode tree, float[][] distance, GroupingOptions options)
    {
        var n = tree.Items.Count;
        var cut = new List<ClusterNode> { tree };
        var best = new List<ClusterNode>(cut);
        // One group is the answer unless some division is clear enough to beat this.
        var bestScore = options.MinSeparation;

        for (var count = 2; count <= Math.Min(MaxGroups, n / 2); count++)
        {
            var loosest = cut.Where(c => c.Left is not null).MaxBy(c => c.Height);
            if (loosest is null) break;
            cut.Remove(loosest);
            cut.Add(loosest.Left!);
            cut.Add(loosest.Right!);

            var score = Silhouettes(cut, distance).Average();
            if (score > bestScore)
                (bestScore, best) = (score, new List<ClusterNode>(cut));
        }
        return best;
    }

    /// <summary>
    /// For each item, how much nearer it is on average to its own group than to the next
    /// nearest group, from -1 (belongs elsewhere) to 1 (clearly at home). 0 when alone.
    /// </summary>
    public static double[] Silhouettes(IReadOnlyList<ClusterNode> cut, float[][] distance)
    {
        var result = new double[distance.Length];
        if (cut.Count < 2) return result;

        Parallel.For(0, cut.Count, own =>
        {
            if (cut[own].Items.Count == 1) return;
            foreach (var i in cut[own].Items)
            {
                double inside = 0, nearest = double.PositiveInfinity;
                for (var c = 0; c < cut.Count; c++)
                {
                    double sum = 0;
                    foreach (var j in cut[c].Items) sum += distance[i][j];
                    if (c == own) inside = sum / (cut[c].Items.Count - 1);
                    else nearest = Math.Min(nearest, sum / cut[c].Items.Count);
                }
                var larger = Math.Max(inside, nearest);
                result[i] = larger > 0 ? (nearest - inside) / larger : 0;
            }
        });
        return result;
    }
}
