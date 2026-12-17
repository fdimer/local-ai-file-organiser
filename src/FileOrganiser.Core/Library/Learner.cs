using FileOrganiser.Core.Embedding;

namespace FileOrganiser.Core.Library;

/// <param name="Neighbours">How many of a group's nearest files a new file is compared with.</param>
/// <param name="MinMargin">How much nearer the best group must be than the next best.</param>
/// <param name="MaxShare">
/// How far a file may be from a group, as a share of its average distance to all files.
/// Beyond it the file probably belongs to no group yet. Most files are in that position
/// while only a few groups have been confirmed.
/// </param>
public sealed record LearnerOptions(int Neighbours = 3, double MinMargin = 0.1, double MaxShare = 0.78);

/// <summary>A confirmed group as the learner sees it.</summary>
/// <param name="Members">Vectors of the files confirmed in the group itself, not in groups beneath it.</param>
/// <param name="Rejected">Vectors of files the user said do not belong in it.</param>
public sealed record LearnedGroup(
    int Id, int? Parent, IReadOnlyList<float[]> Members, IReadOnlyList<float[]> Rejected);

/// <summary>
/// Suggests a confirmed group for a file, from the files the user has already placed.
///
/// This is a nearest-neighbour classifier. There is no training step: the confirmed files
/// themselves are the model, so every decision counts at once and can be undone by
/// removing it. It works down the tree from the top, going into a smaller group only while
/// one of them clearly fits better than its neighbours and than the larger group's other files, and otherwise stops where it is. It says nothing when:
/// - two groups fit almost equally well,
/// - the file is hardly nearer to the group than to files in general, or
/// - the file is nearer to one the user rejected from the group than to any file in it.
/// </summary>
public sealed class Learner
{
    private sealed record Candidate(int Id, int? Parent, IReadOnlyList<float[]> Members, IReadOnlyList<float[]> Rejected);

    private readonly LearnerOptions _options;
    private readonly ILookup<int?, Candidate> _children;
    private readonly Dictionary<int, Candidate> _loose;
    private readonly float[]? _middle;

    /// <param name="everyFile">Vectors of all files, confirmed or not, to show how far apart files are in general.</param>
    public Learner(IReadOnlyList<LearnedGroup> groups, IReadOnlyList<float[]> everyFile, LearnerOptions? options = null)
    {
        _options = options ?? new LearnerOptions();

        // A group is represented by everything in it, at any depth.
        var below = groups.ToLookup(g => g.Parent);
        List<float[]> Everything(LearnedGroup g) => [.. g.Members, .. below[g.Id].SelectMany(Everything)];
        var all = groups.Select(g => (Group: g, Members: Everything(g))).Where(g => g.Members.Count > 0).ToList();

        _children = all
            .Select(g => new Candidate(g.Group.Id, g.Group.Parent, g.Members, g.Group.Rejected))
            .ToLookup(c => c.Parent);
        // Files placed in a group itself compete with the groups inside it.
        _loose = groups.Where(g => g.Members.Count > 0)
            .ToDictionary(g => g.Id, g => new Candidate(g.Id, g.Id, g.Members, []));

        // For vectors of length 1, the average distance to many follows from their average.
        if (everyFile.Count > 0)
        {
            _middle = new float[everyFile[0].Length];
            foreach (var vector in everyFile)
                for (var i = 0; i < _middle.Length; i++)
                    _middle[i] += vector[i] / everyFile.Count;
        }
    }

    /// <summary>The group suggested for a file, or null when unsure.</summary>
    /// <param name="excluded">Groups the user has already turned down for this very file.</param>
    public int? Suggest(float[] vector, IReadOnlySet<int>? excluded = null)
    {
        // The distance to all files is the same question at every level, so ask it once.
        var general = _middle is null ? double.PositiveInfinity : Distance(vector, _middle);
        int? place = null;
        while (true)
        {
            var candidates = _children[place];
            if (!candidates.Any()) return place;
            if (place is { } here && _loose.TryGetValue(here, out var loose))
                candidates = candidates.Append(loose);
            if (Best(vector, candidates, excluded, general) is not { } next || next == place) return place;
            place = next;
        }
    }

    private int? Best(float[] vector, IEnumerable<Candidate> candidates, IReadOnlySet<int>? excluded, double general)
    {
        var ranked = candidates
            .Select(c => (Group: c, Distance: Nearness(vector, c.Members)))
            .OrderBy(c => c.Distance)
            .ToList();
        if (ranked.Count == 0) return null;

        // An excluded group still competes: if it fits best, a worse one is not the answer.
        var (best, distance) = ranked[0];
        if (excluded?.Contains(best.Id) == true) return null;
        if (ranked.Count > 1 && distance > (1 - _options.MinMargin) * ranked[1].Distance) return null;
        if (distance > _options.MaxShare * general) return null;
        if (best.Rejected.Count > 0
            && best.Rejected.Min(r => Distance(vector, r)) < best.Members.Min(m => Distance(vector, m))) return null;
        return best.Id;
    }

    /// <summary>The average distance to the nearest few of these files.</summary>
    private double Nearness(float[] vector, IEnumerable<float[]> members) =>
        members.Select(m => Distance(vector, m)).Order().Take(_options.Neighbours).Average();

    /// <summary>Squared distance between two vectors of length 1, or the average from one to many, given their average.</summary>
    private static double Distance(float[] a, float[] b) => Math.Max(0, 2 - 2 * TextEmbedder.Similarity(a, b));
}
