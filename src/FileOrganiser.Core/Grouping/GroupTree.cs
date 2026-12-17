namespace FileOrganiser.Core.Grouping;

/// <summary>A suggested group, with any smaller groups found inside it.</summary>
/// <param name="Items">All files in the group, at any depth, as positions in the input.</param>
/// <param name="Children">Groups within this one, largest first. They need not cover every file.</param>
public sealed record TreeGroup(IReadOnlyList<int> Items, IReadOnlyList<TreeGroup> Children)
{
    /// <summary>Files that belong to this group but to none of the groups inside it.</summary>
    public IReadOnlyList<int> Loose => Items.Except(Children.SelectMany(c => c.Items)).Order().ToList();

    /// <summary>This group and every group inside it.</summary>
    public IEnumerable<TreeGroup> All() => Children.SelectMany(c => c.All()).Prepend(this);
}

/// <param name="Groups">The groups at the top of the tree, largest first.</param>
/// <param name="Ungrouped">Files in no group at all.</param>
public sealed record TreeGrouping(IReadOnlyList<TreeGroup> Groups, IReadOnlyList<int> Ungrouped)
{
    public IEnumerable<TreeGroup> All() => Groups.SelectMany(g => g.All());
}

/// <summary>
/// Stage 4 of the pipeline, for the virtual tree: groups with groups inside them.
///
/// A flat grouping must settle on one level of detail, and no rule for choosing it suits
/// every collection. A tree does not have to choose. The clustering already yields a tree,
/// but one that divides everything in two, again and again, down to single files. Most of
/// those divisions mean nothing. A branch is shown as a group only when:
/// - it is one of the groups of the best flat division (and, if it has several groups inside,
///   its two halves are clearly related: the best flat division may be as crude as
///   "invoices" and "everything else"), or
/// - its files are clearly nearer to each other than to the branch it was divided from or,
///   for a branch that joins several flat groups, its two halves are clearly nearer to each
///   other than to that branch. (Averaging over all its files would not do: two unrelated
///   topics, each tight in itself, would pass.)
/// Branches that fail are skipped, and any real groups inside them move up a level.
/// </summary>
public static class GroupTree
{
    private const int MinGroupSize = 3;

    /// <summary>
    /// How much nearer the files of a group of three must be to each other than to the
    /// neighbouring branch. Larger groups need less, as many files agreeing is better
    /// evidence than three.
    /// </summary>
    private const double MinContrast = 0.2;

    /// <summary>How much nearer two halves must be to each other than to the neighbouring branch.</summary>
    private const double MinKinship = 0.15;

    /// <summary>The same, for a group of the flat division that has several groups inside it.</summary>
    private const double MinKinshipOfFlat = 0.2;

    /// <summary>An only child holding at least this share of its parent adds a level but says nothing.</summary>
    private const double SameAsParent = 0.75;

    public static TreeGrouping Build(IReadOnlyList<float[]> vectors)
    {
        var n = vectors.Count;
        if (n < MinGroupSize)
            return new TreeGrouping([], Enumerable.Range(0, n).ToList());

        var distance = ClusterTree.Distances(vectors);
        var tree = ClusterTree.Build(distance);
        var flat = Grouper.BestCut(tree, distance, new GroupingOptions()).ToHashSet();

        var groups = Inside(tree, flat, flat.Contains(tree), distance).Groups;
        var grouped = groups.SelectMany(g => g.Items).ToHashSet();
        return new TreeGrouping(groups, Enumerable.Range(0, n).Where(i => !grouped.Contains(i)).ToList());
    }

    /// <summary>The groups found below a branch, the sum of distances over its pairs
    /// of files, and the average distance between its two halves.</summary>
    /// <param name="withinFlat">The branch is one of the flat groups or lies inside one.</param>
    private static (List<TreeGroup> Groups, double Within, double Halves) Inside(
        ClusterNode branch, HashSet<ClusterNode> flat, bool withinFlat, float[][] distance)
    {
        if (branch.Left is null || branch.Right is null) return ([], 0, 0);

        var left = Inside(branch.Left, flat, withinFlat || flat.Contains(branch.Left), distance);
        var right = Inside(branch.Right, flat, withinFlat || flat.Contains(branch.Right), distance);
        double between = 0;
        foreach (var i in branch.Left.Items)
            foreach (var j in branch.Right.Items)
                between += distance[i][j];

        var average = between / ((double)branch.Left.Items.Count * branch.Right.Items.Count);
        var groups = new List<TreeGroup>();
        Add(branch.Left, left);
        Add(branch.Right, right);
        return (groups.OrderByDescending(g => g.Items.Count).ThenBy(g => g.Items[0]).ToList(),
            left.Within + right.Within + between, average);

        void Add(ClusterNode side, (List<TreeGroup> Groups, double Within, double Halves) inside)
        {
            var count = side.Items.Count;
            // A branch that is in no flat group, nor is one, joins several of them.
            var joinsFlatGroups = !withinFlat && !flat.Contains(side);
            var kinship = average > 0 ? 1 - inside.Halves / average : 0;
            var real = count >= MinGroupSize
                && (flat.Contains(side) ? inside.Groups.Count < 2 || kinship >= MinKinshipOfFlat
                    : joinsFlatGroups ? kinship >= MinKinship
                    : Contrast(count, inside.Within, average));
            if (real)
                groups.Add(new TreeGroup(side.Items.Order().ToList(), Simplified(count, inside.Groups)));
            else
                groups.AddRange(inside.Groups);
        }
    }

    private static bool Contrast(int count, double within, double averageToOther)
    {
        var averageWithin = within / (count * (count - 1.0) / 2);
        return averageToOther > 0
               && 1 - averageWithin / averageToOther >= MinContrast * Math.Sqrt((double)MinGroupSize / count);
    }

    private static IReadOnlyList<TreeGroup> Simplified(int parentCount, IReadOnlyList<TreeGroup> children)
    {
        while (children.Count == 1 && children[0].Items.Count >= SameAsParent * parentCount)
            children = children[0].Children;
        return children;
    }
}
