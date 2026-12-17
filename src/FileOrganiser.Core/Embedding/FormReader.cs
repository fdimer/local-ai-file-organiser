using System.Text.RegularExpressions;

namespace FileOrganiser.Core.Embedding;

/// <summary>
/// Evidence about the form of a text rather than its subject: what tells a leaflet from a
/// report or a letter, whatever they are about.
/// </summary>
public static partial class FormReader
{
    // Words that carry style, not subject. Most are the small words every text is built on;
    // the rest are the courtesies of letters and the verbs of instructions.
    private static readonly HashSet<string> SmallWordSet = Words(
        "a an the this that these those i me my we us our you your he him his she her it its they them their who whom " +
        "which what when where why how and or but if so because while before after until than as of in on at by for " +
        "from to with without into onto over under between through during about against within per up down out off " +
        "again is am are was were be been being do does did have has had can could may might must shall should will " +
        "would not no nor only also very more most much less least some any all each every both few many one two " +
        "three first second next last please dear yours sincerely regards faithfully wishes kind best thank thanks " +
        "grateful writing confirm tell ask call ring keep take use make see let try there here then now");

    private static readonly HashSet<string> You = Words("you your yours");
    private static readonly HashSet<string> Writer = Words("i me my we us our");
    private static readonly HashSet<string> Courtesy = Words("dear sincerely regards faithfully wishes mr mrs ms miss dr sir madam");
    private static readonly HashSet<string> Past = Words("was were been");
    private static readonly HashSet<string> Present = Words("is are");
    private static readonly HashSet<string> Request = Words("will would could please");
    private static readonly HashSet<string> Formal = Words("the of by");
    private static readonly HashSet<string> Advice = Words("not never do if");

    /// <summary>The text with every word that could reveal its subject taken out.</summary>
    public static string SmallWords(string text) =>
        Spaces().Replace(Word().Replace(text, m => SmallWordSet.Contains(m.Value.ToLowerInvariant()) ? m.Value : ""), " ").Trim();

    /// <summary>
    /// Measures of form, such as the length of sentences and the share of "you". They are on
    /// different scales, and mean something only beside those of other files. Null without words.
    /// </summary>
    public static float[]? Clues(string text)
    {
        var words = Word().Matches(text).Select(m => m.Value.ToLowerInvariant()).ToArray();
        if (words.Length == 0) return null;
        var sentences = SentenceEnd().Split(text).Where(s => s.Length > 1).ToArray();
        double count = words.Length, lines = Math.Max(1, sentences.Length), length = text.Length;
        double Share(HashSet<string> set) => words.Count(set.Contains) / count;

        double[] clues =
        [
            Math.Log(count), count / lines, words.Average(w => (double)w.Length), words.Count(w => w.Length > 8) / count,
            Share(You), Share(Writer), Share(Courtesy), Share(Past), Share(Present), Share(Request), Share(Formal), Share(Advice),
            words.Count(w => w.EndsWith("ed", StringComparison.Ordinal)) / count,
            text.Count(char.IsDigit) / length,
            text.Count(c => c is '%' or '(' or ')' or '=' or '<' or ':') / length,
            sentences.Count(s => s.EndsWith('?')) / lines,
            sentences.Count(s => s.Split(' ').Length <= 8) / lines,
        ];
        return clues.Select(c => (float)c).ToArray();
    }

    /// <summary>
    /// One vector of length 1 for each file, near to those of files of the same form. Each clue
    /// is measured against the collection, so the vectors change with it.
    /// </summary>
    /// <param name="clues">From <see cref="Clues"/>.</param>
    /// <param name="smallWords">The embedding of <see cref="SmallWords"/>.</param>
    public static IReadOnlyList<float[]> Combine(IReadOnlyList<float[]> clues, IReadOnlyList<float[]> smallWords)
    {
        const double clueShare = 0.3;
        if (clues.Count == 0) return [];

        var standard = Centred(clues, divide: true);
        var words = Centred(smallWords, divide: false);
        return standard.Zip(words, (c, w) =>
            c.Select(x => (float)(x * Math.Sqrt(clueShare))).Concat(w.Select(x => (float)(x * Math.Sqrt(1 - clueShare)))).ToArray()).ToList();
    }

    /// <summary>Takes the average file away from each and scales the rest to length 1.</summary>
    /// <param name="divide">Also put every number on the same scale, and limit extremes.</param>
    private static List<double[]> Centred(IReadOnlyList<float[]> rows, bool divide)
    {
        var size = rows[0].Length;
        var result = rows.Select(_ => new double[size]).ToList();
        for (var d = 0; d < size; d++)
        {
            var mean = rows.Average(r => (double)r[d]);
            var spread = divide ? Math.Sqrt(rows.Average(r => (r[d] - mean) * (r[d] - mean))) : 1;
            for (var i = 0; i < rows.Count; i++)
                result[i][d] = !divide ? rows[i][d] - mean
                    : spread > 1e-9 ? Math.Clamp((rows[i][d] - mean) / spread, -2.5, 2.5) : 0;
        }
        foreach (var row in result)
        {
            var length = Math.Sqrt(row.Sum(x => x * x));
            for (var d = 0; d < size && length > 0; d++) row[d] /= length;
        }
        return result;
    }

    private static HashSet<string> Words(string list) => list.Split(' ').ToHashSet();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Word();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceEnd();
}
