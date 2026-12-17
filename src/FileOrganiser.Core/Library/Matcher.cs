using FileOrganiser.Core.Embedding;

namespace FileOrganiser.Core.Library;

/// <summary>
/// Finds the confirmed groups a file fits, working down the tree. Each group learns from
/// the evidence that suits it: what the files are about, or what kind of document they are.
/// The two are judged apart, so a leaflet about the heart can fit both "Leaflets" and
/// "Heart failure", and the user chooses.
/// </summary>
public sealed class Matcher
{
    // A type needs four or so examples. Limits chosen on two sets of documents and checked
    // once on a third.
    private static readonly LearnerOptions ForSubject = new();
    private static readonly LearnerOptions ForType = new(MaxShare: 0.8);

    private readonly FileIndex _index;
    private readonly Dictionary<Basis, Dictionary<int, float[]>> _vectors = [];
    private readonly Dictionary<(int? Parent, Basis, bool WithLoose), Learner?> _learners = [];

    public Matcher(FileIndex index)
    {
        _index = index;
        _vectors[Basis.Subject] = index.Files.Where(f => f.Vector is not null).ToDictionary(f => f.Id, f => f.Vector!);

        // Costly for many files, so only when some group needs it.
        _vectors[Basis.Type] = [];
        if (index.Groups.Any(g => g.Basis == Basis.Type))
        {
            var files = index.Files.Where(f => f.FormClues is not null && f.SmallWords is not null).ToList();
            var combined = FormReader.Combine(files.Select(f => f.FormClues!).ToList(), files.Select(f => f.SmallWords!).ToList());
            for (var i = 0; i < files.Count; i++)
                _vectors[Basis.Type][files[i].Id] = combined[i];
        }
    }

    /// <summary>The groups a file fits: at most one by subject and one by type at the starting level.</summary>
    /// <param name="inside">Look only at the groups inside this one, or at the top of the tree when null.</param>
    public IReadOnlyList<ConfirmedGroup> For(IndexedFile file, ConfirmedGroup? inside = null) =>
        Enum.GetValues<Basis>()
            .Select(basis => Next(file, inside?.Id, basis, withLoose: false))
            .OfType<int>()
            .Select(id => _index.Groups.First(g => g.Id == Down(file, id)))
            .ToList();

    /// <summary>Goes into smaller groups for as long as just one of them fits.</summary>
    private int Down(IndexedFile file, int group)
    {
        while (true)
        {
            var fits = Enum.GetValues<Basis>()
                .Select(basis => Next(file, group, basis, withLoose: true))
                .OfType<int>().Where(id => id != group).ToList();
            if (fits.Count != 1) return group;
            group = fits[0];
        }
    }

    private int? Next(IndexedFile file, int? parent, Basis basis, bool withLoose)
    {
        if (!_vectors[basis].TryGetValue(file.Id, out var vector)) return null;
        if (!_learners.TryGetValue((parent, basis, withLoose), out var learner))
            _learners[(parent, basis, withLoose)] = learner = Teach(parent, basis, withLoose);
        return learner?.Suggest(vector, file.NotGroups);
    }

    private Learner? Teach(int? parent, Basis basis, bool withLoose)
    {
        var vectors = _vectors[basis];
        List<float[]> Of(Func<IndexedFile, bool> chosen) =>
            _index.Files.Where(chosen).Where(f => vectors.ContainsKey(f.Id)).Select(f => vectors[f.Id]).ToList();

        var groups = new List<LearnedGroup>();
        foreach (var group in _index.Groups.Where(g => g.Parent == parent && g.Basis == basis))
        {
            var within = _index.Within(group.Id);
            groups.Add(new LearnedGroup(group.Id, null,
                Of(f => f.Groups.Overlaps(within)), Of(f => f.NotGroups.Contains(group.Id))));
        }
        if (groups.Count == 0) return null;

        // Files left in the larger group itself compete with the smaller groups inside it.
        if (withLoose && parent is { } here)
            groups.Add(new LearnedGroup(here, null, Of(f => f.Groups.Contains(here)), []));
        return new Learner(groups, vectors.Values.ToList(), basis == Basis.Type ? ForType : ForSubject);
    }
}
