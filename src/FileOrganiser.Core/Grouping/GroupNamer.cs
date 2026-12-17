using System.Text.RegularExpressions;
using FileOrganiser.Core.Embedding;

namespace FileOrganiser.Core.Grouping;

/// <summary>
/// Suggests a name for each group from its most distinctive words: those found in many of
/// the group's files and few of the others and, of those, the ones closest in meaning to
/// the group as a whole. The user is expected to rename where needed.
/// </summary>
public static partial class GroupNamer
{
    private static readonly HashSet<string> CommonWords = new((
        "about above after again all also always and another any are ask back because been before being below " +
        "best better between both but came can cannot come could day days did does done down each else even every " +
        "few find first for found from gave get gets give given goes going good got had has have her here him his " +
        "how into its just keep kept know last later least left less let like little long look made make makes " +
        "many may more most much must near need needs never new next not nothing now off often old once one only " +
        "other our out over own part per please put same say see set she should show side since small some soon " +
        "still such take than that the their them then there these they thing this those three through time times " +
        "too took two under until use used uses using very want was way well went were what when where which while " +
        "who why will with within without work would year years yet you your").Split(' '));

    private const int Candidates = 25;

    /// <param name="groups">Positions of each group's files in the two lists that follow.</param>
    /// <param name="embed">Turns a word into a vector, with the model that made <paramref name="vectors"/>.</param>
    public static IReadOnlyList<string> Name(
        IReadOnlyList<IReadOnlyList<int>> groups,
        IReadOnlyList<string> texts,
        IReadOnlyList<float[]> vectors,
        Func<string, float[]?> embed,
        int words = 2) =>
        Name(groups, texts.Select(t => (IReadOnlyCollection<string>)WordsOf(t, int.MaxValue)).ToList(), vectors, embed, words);

    /// <param name="perText">The different words of each file, from <see cref="WordsOf"/>.</param>
    public static IReadOnlyList<string> Name(
        IReadOnlyList<IReadOnlyList<int>> groups,
        IReadOnlyList<IReadOnlyCollection<string>> perText,
        IReadOnlyList<float[]> vectors,
        Func<string, float[]?> embed,
        int words = 2)
    {
        var centres = groups.Select(g => Centre(g, vectors)).ToList();
        var known = new Dictionary<string, float[]?>();

        // Similarity to this group, less the average over all groups: a word that is
        // equally near to everything says nothing about this group in particular.
        double Fit(string word, int group)
        {
            if (!known.TryGetValue(word, out var vector))
                known[word] = vector = embed(word);
            if (vector is null) return double.NegativeInfinity;
            var own = TextEmbedder.Similarity(vector, centres[group]);
            return centres.Count == 1 ? own : own - centres.Average(c => TextEmbedder.Similarity(vector, c));
        }

        var overall = new Dictionary<string, int>();
        foreach (var word in perText.SelectMany(w => w))
            overall[word] = overall.GetValueOrDefault(word) + 1;

        var names = new List<string>();
        for (var g = 0; g < groups.Count; g++)
        {
            var group = groups[g];
            var counts = new Dictionary<string, int>();
            foreach (var word in group.SelectMany(i => perText[i]))
                counts[word] = counts.GetValueOrDefault(word) + 1;

            var ranked = counts
                .Where(c => c.Value >= 2)
                .OrderByDescending(c => c.Value * Math.Log((perText.Count + 1.0) / overall[c.Key]))
                .ThenBy(c => c.Key, StringComparer.Ordinal)
                .Select(c => c.Key)
                .Take(Candidates)
                .ToList()
                .OrderByDescending(word => Fit(word, g));

            var chosen = new List<string>();
            foreach (var word in ranked)
            {
                if (chosen.Count == words) break;
                // "dog" and "dogs" say the same thing twice.
                if (!chosen.Any(c => c.StartsWith(word, StringComparison.Ordinal) || word.StartsWith(c, StringComparison.Ordinal)))
                    chosen.Add(word);
            }

            var name = chosen.Count > 0 ? string.Join(" and ", chosen) : "group";
            name = char.ToUpperInvariant(name[0]) + name[1..];
            var unique = name;
            for (var n = 2; names.Contains(unique, StringComparer.OrdinalIgnoreCase); n++)
                unique = $"{name} {n}";
            names.Add(unique);
        }
        return names;
    }

    private static float[] Centre(IReadOnlyList<int> group, IReadOnlyList<float[]> vectors)
    {
        var centre = new float[vectors[group[0]].Length];
        foreach (var i in group)
            for (var d = 0; d < centre.Length; d++)
                centre[d] += vectors[i][d] / group.Count;
        return centre;
    }

    /// <summary>The different words of a text that could be part of a name, most frequent first.</summary>
    public static IReadOnlyList<string> WordsOf(string text, int most) =>
        WordPattern().Matches(text)
            .Select(m => m.Value.ToLowerInvariant())
            .Where(w => w.Length >= 3 && !CommonWords.Contains(w))
            .GroupBy(w => w)
            .OrderByDescending(g => g.Count())
            .Take(most)
            .Select(g => g.Key)
            .ToList();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex WordPattern();
}
