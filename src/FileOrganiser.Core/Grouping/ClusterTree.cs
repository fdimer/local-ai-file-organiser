namespace FileOrganiser.Core.Grouping;

/// <summary>A branch of the tree: a set of items, and the two smaller branches it was joined from.</summary>
public sealed class ClusterNode
{
    public required IReadOnlyList<int> Items { get; init; }
    public ClusterNode? Left { get; init; }
    public ClusterNode? Right { get; init; }

    /// <summary>How far apart the two sub-branches were when joined. Never less than theirs.</summary>
    public double Height { get; init; }

    /// <summary>
    /// How clearly the two sub-branches stand apart: the mean silhouette of the items.
    /// Near 0, the division is arbitrary; the higher, the more real it is. 0 for a single item.
    /// </summary>
    public double Separation { get; init; }
}

/// <summary>
/// Hierarchical clustering. Starts with every item on its own and keeps joining the two
/// groups whose union is tightest (Ward's method), which gives a tree from single items
/// up to the whole collection.
/// </summary>
public static class ClusterTree
{
    /// <summary>The squared distance between every two vectors.</summary>
    /// <param name="vectors">Vectors of length 1, all with the same number of dimensions.</param>
    public static float[][] Distances(IReadOnlyList<float[]> vectors)
    {
        var n = vectors.Count;
        var distance = new float[n][];
        Parallel.For(0, n, i =>
        {
            distance[i] = new float[n];
            for (var j = 0; j < n; j++)
                distance[i][j] = i == j ? 0 : SquaredDistance(vectors[i], vectors[j]);
        });
        return distance;
    }

    public static ClusterNode Build(float[][] distance)
    {
        var n = distance.Length;
        ArgumentOutOfRangeException.ThrowIfZero(n, nameof(distance));

        // The joining updates its distances in place; the silhouette needs the originals.
        var ward = distance.Select(row => (float[])row.Clone()).ToArray();
        var nodes = Enumerable.Range(0, n).Select(i => new ClusterNode { Items = [i] }).ToArray();
        var active = Enumerable.Repeat(true, n).ToArray();
        var chain = new List<int>();

        // Nearest-neighbour chain: follow nearest neighbours until two groups are each
        // other's nearest, then join them. Same tree as searching all pairs, far quicker.
        for (var joins = 0; joins < n - 1;)
        {
            if (chain.Count == 0)
                chain.Add(Array.IndexOf(active, true));

            var a = chain[^1];
            var b = chain.Count > 1 ? chain[^2] : -1;
            var best = b >= 0 ? ward[a][b] : float.PositiveInfinity;
            for (var k = 0; k < n; k++)
                if (active[k] && k != a && ward[a][k] < best)
                    (best, b) = (ward[a][k], k);

            if (chain.Count < 2 || b != chain[^2])
            {
                chain.Add(b);
                continue;
            }

            chain.RemoveRange(chain.Count - 2, 2);
            double sizeA = nodes[a].Items.Count, sizeB = nodes[b].Items.Count;
            for (var k = 0; k < n; k++)
            {
                if (!active[k] || k == a || k == b) continue;
                double sizeK = nodes[k].Items.Count;
                var joined = ((sizeA + sizeK) * ward[a][k] + (sizeB + sizeK) * ward[b][k] - sizeK * best)
                             / (sizeA + sizeB + sizeK);
                ward[a][k] = ward[k][a] = (float)joined;
            }
            active[b] = false;
            nodes[a] = new ClusterNode
            {
                Items = [.. nodes[a].Items, .. nodes[b].Items],
                Left = nodes[a],
                Right = nodes[b],
                Height = best,
                Separation = Separation(nodes[a].Items, nodes[b].Items, distance),
            };
            joins++;
        }

        return nodes[Array.IndexOf(active, true)];
    }

    /// <summary>
    /// Mean silhouette: for each item, how much nearer it is on average to its own side
    /// than to the other side, as a fraction of the larger of the two.
    /// </summary>
    private static double Separation(IReadOnlyList<int> left, IReadOnlyList<int> right, float[][] distance)
    {
        double Side(IReadOnlyList<int> own, IReadOnlyList<int> other)
        {
            if (own.Count == 1) return 0;
            double total = 0;
            foreach (var i in own)
            {
                double inside = 0, outside = 0;
                foreach (var j in own) inside += distance[i][j];
                foreach (var j in other) outside += distance[i][j];
                inside /= own.Count - 1;
                outside /= other.Count;
                var larger = Math.Max(inside, outside);
                if (larger > 0) total += (outside - inside) / larger;
            }
            return total;
        }

        return (Side(left, right) + Side(right, left)) / (left.Count + right.Count);
    }

    private static float SquaredDistance(float[] a, float[] b)
    {
        float sum = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var d = a[i] - b[i];
            sum += d * d;
        }
        return sum;
    }
}
