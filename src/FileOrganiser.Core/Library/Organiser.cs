using FileOrganiser.Core.Grouping;

namespace FileOrganiser.Core.Library;

/// <summary>A new group suggested for files that fit no confirmed group.</summary>
/// <param name="Number">What the user calls it by, such as S2 or S2.1.</param>
/// <param name="Files">Every file in it, at any depth.</param>
/// <param name="Within">The confirmed group it would be part of, when that group is being divided.</param>
public sealed record ProposedGroup(
    string Number, string Name, IReadOnlyList<IndexedFile> Files, IReadOnlyList<ProposedGroup> Children, int? Within = null)
{
    public IEnumerable<IndexedFile> Loose => Files.Except(Children.SelectMany(c => c.Files));
    public IEnumerable<ProposedGroup> All() => Children.SelectMany(c => c.All()).Prepend(this);
}

/// <param name="Additions">Files suggested for groups the user has already confirmed.</param>
/// <param name="NewGroups">Groups suggested among the files that are left, or inside a group being divided.</param>
/// <param name="Unplaced">Files with no suggestion.</param>
public sealed record Proposal(
    IReadOnlyList<(IndexedFile File, ConfirmedGroup Group)> Additions,
    IReadOnlyList<ProposedGroup> NewGroups,
    IReadOnlyList<IndexedFile> Unplaced);

/// <summary>
/// The virtual tree. Works out suggestions from the index, and records the user's decisions
/// in it. Nothing here touches a file on disk, and only a user's decision changes the
/// confirmed tree. Suggested new groups are worked out once and then stay put, with the
/// same names and numbers, until <see cref="Refresh"/> or a new look at the folder. Files
/// leave them as they are placed. Suggestions for confirmed groups follow every decision.
/// </summary>
/// <param name="embed">Turns a word into a vector, for naming groups.</param>
public sealed class Organiser(FileIndex index, Func<string, float[]?> embed)
{
    public const char Separator = '/';

    public FileIndex Index => index;

    /// <summary>Has the suggested new groups worked out again, from the files not yet placed.</summary>
    public void Refresh() => index.Suggestions = null;

    public Proposal Propose()
    {
        var waiting = index.Files
            .Where(f => f.Groups.Count == 0 && f.Presence is (Presence.Here or Presence.CloudOnly))
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var learner = new Learner(index.Groups.Select(Learned).ToList(),
            index.Files.Where(f => f.Vector is not null).Select(f => f.Vector!).ToList());
        var groups = index.Groups.ToDictionary(g => g.Id);

        ConfirmedGroup? Fits(IndexedFile file) =>
            file.Vector is not null && learner.Suggest(file.Vector, file.NotGroups) is { } id ? groups[id] : null;

        if (index.Suggestions is null)
        {
            var left = waiting.Where(f => f.Vector is not null && Fits(f) is null).ToList();
            var tree = GroupTree.Build(left.Select(f => f.Vector!).ToList());
            index.Suggestions = Named(WithoutRejected(tree.Groups, left), left, "S");
        }

        var available = waiting.ToDictionary(f => f.Id);
        var proposed = index.Suggestions.Select(s => Remaining(s, available)).OfType<ProposedGroup>().ToList();
        var grouped = proposed.SelectMany(g => g.Files).ToHashSet();
        var others = waiting.Where(f => !grouped.Contains(f)).Select(f => (File: f, Group: Fits(f))).ToList();
        foreach (var division in index.Divisions)
        {
            // Files the user has since taken out of the group are no longer part of this.
            var inside = index.Files
                .Where(f => f.Groups.Contains(division.Group) && f.Presence is (Presence.Here or Presence.CloudOnly))
                .ToDictionary(f => f.Id);
            proposed.AddRange(division.NewGroups.Select(s => Remaining(s, inside, division.Group)).OfType<ProposedGroup>());
            foreach (var (id, group) in division.Fits)
                if (inside.TryGetValue(id, out var file) && groups.TryGetValue(group, out var target) && !file.NotGroups.Contains(group))
                    others.Add((file, target));
        }

        return new Proposal(
            others.Where(o => o.Group is not null).Select(o => (o.File, o.Group!)).ToList(),
            proposed,
            others.Where(o => o.Group is null).Select(o => o.File).ToList());
    }

    /// <summary>What is left of a suggested group once the files placed since are taken out, or null when nothing is.</summary>
    private static ProposedGroup? Remaining(StoredSuggestion stored, Dictionary<int, IndexedFile> available, int? within = null)
    {
        var children = stored.Children.Select(c => Remaining(c, available, within)).OfType<ProposedGroup>().ToList();
        var files = stored.Loose.Where(available.ContainsKey).Select(id => available[id])
            .Concat(children.SelectMany(c => c.Files))
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return files.Count > 0 ? new ProposedGroup(stored.Number, stored.Name, files, children, within) : null;
    }

    /// <summary>Drops groups the user has turned down; groups inside them move up a level.</summary>
    private List<TreeGroup> WithoutRejected(IReadOnlyList<TreeGroup> groups, List<IndexedFile> files)
    {
        var result = new List<TreeGroup>();
        foreach (var group in groups)
        {
            var children = WithoutRejected(group.Children, files);
            var ids = group.Items.Select(i => files[i].Id).ToHashSet();
            // A file more or less does not make it a different group.
            var rejected = index.RejectedSets.Any(r => r.Count(ids.Contains) is var shared && shared * 2 >= r.Count + ids.Count - shared);
            if (rejected) result.AddRange(children);
            else result.Add(group with { Children = children });
        }
        return result;
    }

    /// <summary>Names groups that stand side by side against each other and the files around them.</summary>
    private List<StoredSuggestion> Named(IReadOnlyList<TreeGroup> groups, List<IndexedFile> files, string prefix, IReadOnlyList<int>? around = null)
    {
        if (groups.Count == 0) return [];
        around ??= Enumerable.Range(0, files.Count).ToList();
        var place = around.Select((item, at) => (item, at)).ToDictionary(p => p.item, p => p.at);
        var names = GroupNamer.Name(
            groups.Select(g => (IReadOnlyList<int>)g.Items.Select(i => place[i]).ToList()).ToList(),
            around.Select(i => (IReadOnlyCollection<string>)files[i].Words).ToList(),
            around.Select(i => files[i].Vector!).ToList(),
            embed);
        return groups.Select((g, n) => new StoredSuggestion(
            $"{prefix}{n + 1}", names[n], g.Loose.Select(i => files[i].Id).ToList(),
            Named(g.Children, files, $"{prefix}{n + 1}.", g.Items))).ToList();
    }

    // ---- Dividing a group ----

    /// <summary>
    /// Suggests smaller groups inside a confirmed one, from the files in it alone. What its
    /// files have in common no longer tells them apart, so what is left does: leaflets
    /// gathered in one group divide by their subjects. Files already in a smaller group stay
    /// there, and files that fit one of those are suggested for it first.
    /// </summary>
    /// <returns>How many new groups are suggested, and how many files for groups already there.</returns>
    public (int NewGroups, int Fits) Divide(ConfirmedGroup group)
    {
        var within = index.Within(group.Id);
        var loose = index.Files
            .Where(f => f.Vector is not null && f.Groups.Contains(group.Id) && f.Presence is (Presence.Here or Presence.CloudOnly))
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();

        var smaller = index.Groups.Where(g => g.Id != group.Id && within.Contains(g.Id)).ToList();
        var learner = new Learner(
            smaller.Select(g => Learned(g) with { Parent = g.Parent == group.Id ? null : g.Parent }).ToList(),
            index.Files.Where(f => f.Vector is not null).Select(f => f.Vector!).ToList());
        var fits = new Dictionary<int, int>();
        foreach (var file in loose)
            if (learner.Suggest(file.Vector!, file.NotGroups) is { } id)
                fits[file.Id] = id;

        var left = loose.Where(f => !fits.ContainsKey(f.Id)).ToList();
        var tree = GroupTree.Build(left.Select(f => f.Vector!).ToList());
        var found = WithoutRejected(tree.Groups, left);
        index.Divisions.RemoveAll(d => d.Group == group.Id);
        if (found.Count > 0 || fits.Count > 0)
        {
            var stored = Named(found, left, $"D{index.NextDivision++}.");
            index.Divisions.Add(new StoredDivision(group.Id, stored, fits));
        }
        group.DividedBy = "subject";
        return (found.Count, fits.Count);
    }

    private LearnedGroup Learned(ConfirmedGroup group) => new(
        group.Id, group.Parent,
        index.Files.Where(f => f.Vector is not null && f.Groups.Contains(group.Id)).Select(f => f.Vector!).ToList(),
        index.Files.Where(f => f.Vector is not null && f.NotGroups.Contains(group.Id)).Select(f => f.Vector!).ToList());

    // ---- The user's decisions ----

    /// <summary>
    /// Confirms a suggested group, with the groups inside it. One suggested while dividing a
    /// group is made inside that group, and its files move down into it.
    /// </summary>
    public ConfirmedGroup Accept(ProposedGroup proposed, string? name = null, int? parent = null)
    {
        parent ??= proposed.Within;
        if (proposed.Within is { } divided)
            foreach (var file in proposed.Files)
                file.Groups.Remove(divided);
        var group = Create(Unique(name ?? proposed.Name, parent, mustBeFree: name is not null), parent);
        foreach (var file in proposed.Loose)
            file.Groups.Add(group.Id);
        foreach (var child in proposed.Children)
            Accept(child, null, group.Id);
        return group;
    }

    /// <summary>
    /// Turns a suggested group down, so that it is not suggested again. Groups inside it were
    /// not turned down: they move up a level and keep their numbers.
    /// </summary>
    public void Reject(ProposedGroup proposed)
    {
        index.RejectedSets.Add(proposed.Files.Select(f => f.Id).Order().ToList());
        if (index.Suggestions is not null)
            index.Suggestions = Without(index.Suggestions, proposed.Number);
        for (var i = 0; i < index.Divisions.Count; i++)
            index.Divisions[i] = index.Divisions[i] with { NewGroups = Without(index.Divisions[i].NewGroups, proposed.Number) };
    }

    private static List<StoredSuggestion> Without(List<StoredSuggestion> groups, string number) =>
        groups.SelectMany(g => g.Number == number ? g.Children : [g with { Children = Without(g.Children, number) }]).ToList();

    /// <summary>Says that a file does not belong in a group, whether confirmed there or only suggested.</summary>
    public void Reject(IndexedFile file, ConfirmedGroup group)
    {
        file.Groups.Remove(group.Id);
        file.NotGroups.Add(group.Id);
    }

    /// <summary>
    /// Confirms a file in the group suggested for it. It moves down out of any larger group
    /// around that one; its places elsewhere in the tree are unaffected.
    /// </summary>
    public void Accept(IndexedFile file, ConfirmedGroup suggested)
    {
        var target = Above(suggested.Id);
        file.Groups.ExceptWith(target);
        file.Groups.Add(suggested.Id);
        file.NotGroups.ExceptWith(target);
    }

    /// <summary>Puts a file in a group. Any group it is taken out of, or was suggested for, learns from that.</summary>
    /// <param name="suggested">The group the program had suggested for this file, if any.</param>
    /// <param name="keepOthers">Leave it in its present groups as well.</param>
    public void Place(IndexedFile file, ConfirmedGroup group, ConfirmedGroup? suggested = null, bool keepOthers = false)
    {
        var target = Above(group.Id);
        var wrong = keepOthers ? [] : file.Groups.Append(suggested?.Id ?? group.Id).Where(g => !target.Contains(g)).ToList();
        if (!keepOthers) file.Groups.Clear();
        foreach (var id in wrong)
            file.NotGroups.Add(id);
        file.Groups.Add(group.Id);
        file.NotGroups.ExceptWith(target);
    }

    public void Rename(ConfirmedGroup group, string name)
    {
        if (!string.Equals(group.Name, name, StringComparison.CurrentCultureIgnoreCase))
            name = Unique(name, group.Parent, mustBeFree: true);
        group.Name = Checked(name);
    }

    /// <summary>Moves a group, with everything in it, under another group or to the top.</summary>
    public void Move(ConfirmedGroup group, ConfirmedGroup? parent)
    {
        if (parent is not null && index.Within(group.Id).Contains(parent.Id))
            throw new ArgumentException("A group cannot be moved inside itself.");
        if (group.Parent == parent?.Id) return;
        Unique(group.Name, parent?.Id, mustBeFree: true);
        group.Parent = parent?.Id;
    }

    /// <summary>Removes a group and the groups in it. Its files are free to be suggested again.</summary>
    public void Remove(ConfirmedGroup group)
    {
        var all = index.Within(group.Id);
        foreach (var file in index.Files)
        {
            file.Groups.ExceptWith(all);
            file.NotGroups.ExceptWith(all);
        }
        index.Groups.RemoveAll(g => all.Contains(g.Id));
        index.Divisions.RemoveAll(d => all.Contains(d.Group));
    }

    /// <summary>Finds a group by its path, such as Medical/Heart, or null.</summary>
    public ConfirmedGroup? Find(string path)
    {
        ConfirmedGroup? group = null;
        foreach (var name in path.Split(Separator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            group = index.Groups.FirstOrDefault(g => g.Parent == group?.Id && Same(g.Name, name));
            if (group is null) return null;
        }
        return group;
    }

    /// <summary>Finds a group by its path, creating whatever part of the path is missing.</summary>
    public ConfirmedGroup FindOrCreate(string path)
    {
        ConfirmedGroup? group = null;
        foreach (var name in path.Split(Separator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            group = index.Groups.FirstOrDefault(g => g.Parent == group?.Id && Same(g.Name, name)) ?? Create(name, group?.Id);
        return group ?? throw new ArgumentException("A group needs a name.");
    }

    public string PathOf(ConfirmedGroup group) =>
        group.Parent is { } parent ? PathOf(index.Groups.First(g => g.Id == parent)) + Separator + group.Name : group.Name;

    private HashSet<int> Above(int id)
    {
        var found = new HashSet<int>();
        for (int? next = id; next is { } g; next = index.Groups.First(x => x.Id == g).Parent)
            found.Add(g);
        return found;
    }

    private ConfirmedGroup Create(string name, int? parent)
    {
        var group = new ConfirmedGroup { Id = index.NextGroup++, Name = Checked(name), Parent = parent };
        index.Groups.Add(group);
        return group;
    }

    private string Unique(string name, int? parent, bool mustBeFree)
    {
        bool Taken(string n) => index.Groups.Any(g => g.Parent == parent && Same(g.Name, n));
        if (!Taken(name)) return name;
        if (mustBeFree) throw new ArgumentException($"There is already a group called '{name}' there.");
        var number = 2;
        while (Taken($"{name} {number}")) number++;
        return $"{name} {number}";
    }

    private static string Checked(string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("A group needs a name.");
        if (name.Contains(Separator)) throw new ArgumentException($"A group's name cannot contain '{Separator}'.");
        return name;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);
}
