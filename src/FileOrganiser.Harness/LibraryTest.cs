using FileOrganiser.Core.Analysis;
using FileOrganiser.Core.Embedding;
using FileOrganiser.Core.Library;
using FileOrganiser.Core.Scanning;

namespace FileOrganiser.Harness;

/// <summary>
/// Checks that the user's tree survives what happens to files on disk, and that decisions
/// are remembered. Works in a synthetic folder of its own, because it changes files.
/// </summary>
public static class LibraryTest
{
    /// <summary>Counts how many files are really read.</summary>
    private sealed class Counting(IAnalyser inner) : IAnalyser
    {
        public int Read { get; set; }
        public string Name => inner.Name;
        public IEnumerable<Signal> Analyse(FileEntry file)
        {
            Read++;
            return inner.Analyse(file);
        }
    }

    public static void Check(Action<string, bool> check, string newFolder)
    {
        if (EmbeddingTest.FindModel() is not { } model) return;
        using var embedder = new TextEmbedder(model);
        TestFolder.Create(newFolder);
        var root = PathText.Normalise(newFolder);
        var store = new IndexStore(root + "-index");
        var analyser = new Counting(new TextAnalyser(embedder));
        var updater = new IndexUpdater(analyser, "test/1");
        string OnDisk(string relative) => Path.Combine(root, relative);

        var index = new FileIndex { Root = root };
        var first = updater.Update(index);
        check("the first update adds every file and whole folder",
            first.Added == TestFolder.ExpectedFiles + TestFolder.ExpectedWholeFolders && index.Files.Count == first.Added);
        analyser.Read = 0;
        check("a second update reads nothing again", updater.Update(index).Unchanged == first.Added && analyser.Read == 0);

        var organiser = new Organiser(index, embedder.Embed);
        IndexedFile File(string path) => index.Files.Single(f => f.Path == path);
        var soup = File(@"Recipes\pumpkin soup.txt");
        var proposed = organiser.Propose().NewGroups.SelectMany(g => g.All()).Last(g => g.Files.Contains(soup));
        var recipes = organiser.Accept(proposed, "Cooking");
        check("a confirmed group holds the suggested files",
            proposed.Files.All(f => f.Groups.Count == 1) && organiser.Find("cooking") == recipes);
        check("confirmed files are no longer suggested", !organiser.Propose().NewGroups.SelectMany(g => g.Files).Any(f => f.Groups.Count > 0));

        string Shown(IEnumerable<ProposedGroup> groups) => string.Join("|", groups.SelectMany(g => g.All())
            .Select(g => $"{g.Number} {g.Name} {string.Join(',', g.Files.Select(f => f.Id))}"));
        organiser.Refresh();
        var offered = organiser.Propose().NewGroups;
        var restBefore = Shown(offered.Skip(1));
        var one = organiser.Accept(offered[0]);
        check("the other suggestions stay as they are when one is accepted", Shown(organiser.Propose().NewGroups) == restBefore && restBefore != "");
        store.Save(index);
        check("suggestions are the same after saving and loading",
            Shown(new Organiser(store.Load(root)!, embedder.Embed).Propose().NewGroups) == restBefore);
        organiser.Remove(one);
        check("removing the group brings its suggestion back", Shown(organiser.Propose().NewGroups) == Shown(offered));
        var parent = organiser.Propose().NewGroups.SelectMany(g => g.All()).First(g => g.Children.Count > 0);
        var kept = Shown(parent.Children);
        organiser.Reject(parent);
        check("groups inside a rejected group move up and keep their numbers",
            Shown(organiser.Propose().NewGroups).Contains(kept) && organiser.Propose().NewGroups.All(g => g.Number != parent.Number));
        index.RejectedSets.Clear();
        organiser.Refresh();

        store.Save(index);
        var loaded = store.Load(root)!;
        check("the index is the same after saving and loading",
            loaded.Files.Count == index.Files.Count && loaded.Groups.Single(g => g.Id == recipes.Id).Name == "Cooking"
            && loaded.Files.Zip(index.Files).All(p => p.First.Path == p.Second.Path && p.First.Hash == p.Second.Hash
                && p.First.Groups.SetEquals(p.Second.Groups) && p.First.Words.SequenceEqual(p.Second.Words)
                && (p.First.Vector ?? []).SequenceEqual(p.Second.Vector ?? [])));

        // Moved and renamed at once, in Explorer.
        Directory.CreateDirectory(OnDisk("Kitchen"));
        System.IO.File.Move(OnDisk(soup.Path), OnDisk(@"Kitchen\soup.txt"));
        analyser.Read = 0;
        var report = updater.Update(index);
        check("a moved and renamed file keeps its place without being read again",
            report is { Moved: 1, Added: 0, Missing: 0 } && analyser.Read == 0
            && soup.Path == @"Kitchen\soup.txt" && soup.Groups.Contains(recipes.Id));

        System.IO.File.AppendAllText(OnDisk(soup.Path), " Stir in cream and toasted seeds.");
        report = updater.Update(index);
        check("an edited file is read again and keeps its place",
            report is { Changed: 1, Moved: 0 } && analyser.Read == 1 && soup.Groups.Contains(recipes.Id));

        var contents = System.IO.File.ReadAllBytes(OnDisk(soup.Path));
        System.IO.File.Delete(OnDisk(soup.Path));
        report = updater.Update(index);
        check("a deleted file is remembered as not found",
            report.Missing == 1 && soup is { Presence: Presence.Missing } && soup.Groups.Contains(recipes.Id));
        System.IO.File.WriteAllBytes(OnDisk("soup back again.txt"), contents);
        report = updater.Update(index);
        check("a file that comes back returns to its place",
            report is { Moved: 1, Missing: 0 } && soup.Path == "soup back again.txt" && soup.Groups.Contains(recipes.Id));

        // Documents and projects.
        var design = File(@"CodeProject\docs\design notes.docx");
        System.IO.File.Move(OnDisk(design.Path), OnDisk("design.docx"));
        report = updater.Update(index);
        check("a document moved out of a project is recognised", report.Moved == 1 && design.Path == "design.docx");
        var picture = File(@"Trips\2023 Japan\P1000311.jpg");
        System.IO.File.WriteAllText(OnDisk(@"Trips\2023 Japan\index.html"), "<p>Photos</p>");
        updater.Update(index);
        check("when a folder becomes a project its documents stay and other files are left out",
            picture.Presence == Presence.LeftOut && File(@"Trips\2023 Japan\rail pass.txt").Presence == Presence.Here
            && index.Files.Any(f => f is { IsFolder: true, Path: @"Trips\2023 Japan" }));
        System.IO.File.Delete(OnDisk(@"Trips\2023 Japan\index.html"));
        check("a folder that is no longer a project is not reported as missing",
            updater.Update(index).Missing == 0 && picture.Presence == Presence.Here);

        // Two copies of one vanished file: which is the original cannot be known.
        System.IO.File.Delete(OnDisk(soup.Path));
        System.IO.File.WriteAllBytes(OnDisk("copy a.txt"), contents);
        System.IO.File.WriteAllBytes(OnDisk("copy b.txt"), contents);
        report = updater.Update(index);
        check("only one of two copies takes the old place", report is { Moved: 1, Added: 1 } && index.Files.Count(f => f.Id == soup.Id) == 1);

        var before = Tree(index);
        TestFolderExtra(root, 6);
        updater.Update(index);
        check("new files do not change the confirmed tree", Tree(index) == before);

        // Learning.
        var fresh = index.Files.Where(f => f.Path.StartsWith("new recipe")).ToList();
        var suggestions = organiser.Propose().Additions.Where(a => fresh.Contains(a.File)).ToList();
        check("new files are suggested for the group they resemble",
            suggestions.Count >= 2 && suggestions.All(s => s.Group == recipes));
        check("files on other topics are not suggested for it",
            !organiser.Propose().Additions.Any(a => a.File.Path.StartsWith("Uni") || a.File.Path.Contains("invoice")));
        var turnedDown = suggestions[0].File;
        organiser.Reject(turnedDown, recipes);
        check("a suggestion turned down is not made again", organiser.Propose().Additions.All(a => a.File != turnedDown));
        var elsewhere = organiser.FindOrCreate("Cooking/Desserts");
        organiser.Place(suggestions[1].File, elsewhere, recipes);
        check("placing a file in a smaller group does not count against the larger",
            suggestions[1].File.Groups.SetEquals([elsewhere.Id]) && suggestions[1].File.NotGroups.Count == 0);
        check("a smaller group with one file does not draw in the rest",
            organiser.Propose().Additions.Where(a => fresh.Contains(a.File)).All(a => a.Group == recipes));
        var other = organiser.FindOrCreate("Travel");
        organiser.Place(suggestions[1].File, other);
        check("moving a file out of a group is remembered as a rejection",
            suggestions[1].File.Groups.SetEquals([other.Id]) && suggestions[1].File.NotGroups.Contains(elsewhere.Id));
        organiser.Place(suggestions[1].File, elsewhere, keepOthers: true);
        check("a file can be in two groups", suggestions[1].File.Groups.SetEquals([other.Id, elsewhere.Id]));

        var group = organiser.Propose().NewGroups[0];
        organiser.Reject(group);
        check("a group turned down is not suggested again",
            !organiser.Propose().NewGroups.SelectMany(g => g.All()).Any(g => g.Files.Count == group.Files.Count && g.Files.All(group.Files.Contains)));

        check("a group cannot be moved inside itself", Refused(() => organiser.Move(recipes, elsewhere)));
        check("two groups side by side cannot share a name", Refused(() => organiser.Rename(other, "cooking")));
        organiser.Rename(other, "Trips");
        check("a group can be renamed", organiser.Find("Trips") == other);
        organiser.Move(elsewhere, null);
        check("a group can be moved to the top", organiser.Find("Desserts") == elsewhere);
        organiser.Remove(elsewhere);
        check("removing a group frees its files and leaves no trace",
            organiser.Find("Desserts") is null && !index.Files.Any(f => f.Groups.Contains(elsewhere.Id) || f.NotGroups.Contains(elsewhere.Id)));

        before = Tree(index);
        index.Exceptions.Add("Recipes");
        updater.Update(index);
        check("excluding a folder hides its files but remembers their places",
            index.Files.Where(f => f.Path.StartsWith(@"Recipes\")).All(f => f.Presence == Presence.LeftOut) && Tree(index) == before);
        index.Exceptions.Clear();

        analyser.Read = 0;
        new IndexUpdater(analyser, "test/2").Update(index);
        check("a new model reads every file again and keeps the tree",
            analyser.Read == index.Files.Count(f => !f.IsFolder && f.Presence == Presence.Here) && Tree(index) == before
            && index.Files.Any(f => f.Vector is not null));

        Directory.Move(root, root + "-away");
        report = updater.Update(index);
        check("a folder that cannot be found leaves the index as it was",
            report.Refusal is not null && Tree(index) == before && !index.Files.Any(f => f.Presence == Presence.Missing));
        Directory.Move(root + "-away", root);

        store.Save(index);
        System.IO.File.WriteAllText(store.PathFor(root), "{ damaged");
        var refused = false;
        try { store.Load(root); }
        catch (InvalidDataException) { refused = true; }
        check("a damaged index is reported, not replaced", refused && System.IO.File.Exists(store.PathFor(root) + ".bak"));

        refused = false;
        try { new IndexStore(OnDisk("inside")).Save(index); }
        catch (InvalidOperationException) { refused = true; }
        check("the index is never kept inside the organised folder", refused && !Directory.Exists(OnDisk("inside")));
    }

    /// <summary>Gathers leaflets on several subjects in one group, and divides that group by subject.</summary>
    public static void CheckDividing(Action<string, bool> check, string newFolder)
    {
        if (EmbeddingTest.FindModel() is not { } model) return;
        using var embedder = new TextEmbedder(model);
        var documents = System.IO.File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Corpus", "facets.txt"))
            .Where(l => l.Length > 0 && l[0] != '#')
            .Select(l => l.Split('|', 3))
            .ToDictionary(p => p[1], p => (Subject: p[0].Split('+')[0], Type: p[0].Split('+')[1], Text: p[2]));
        const string late = "palpitations.txt";
        TestFolder.CreateFrom(newFolder, documents.Select(d => (d.Key, d.Value.Text)));

        var index = new FileIndex { Root = PathText.Normalise(newFolder) };
        var updater = new IndexUpdater(new TextAnalyser(embedder), "test/1");
        updater.Update(index);
        var organiser = new Organiser(index, embedder.Embed);
        var leaflets = organiser.FindOrCreate("Leaflets");
        var favourites = organiser.FindOrCreate("Favourites");
        foreach (var file in index.Files.Where(f => documents[f.Path].Type == "leaflet"))
            organiser.Place(file, leaflets);
        var favourite = index.Files.Single(f => f.Path == "your pacemaker.pdf");
        organiser.Place(favourite, favourites, keepOthers: true);
        var elsewhere = index.Files.Where(f => !f.Groups.Contains(leaflets.Id)).Select(f => (f.Id, string.Join(',', f.Groups))).ToList();

        organiser.Divide(leaflets);
        var inside = organiser.Propose().NewGroups.Where(g => g.Within == leaflets.Id).ToList();
        string SubjectsOf(ProposedGroup g) => string.Join(",", g.Files.Select(f => documents[f.Path].Subject).Distinct());
        // Heart and thyroid may come under a health heading of their own.
        var single = inside.SelectMany(g => g.All()).Where(g => g.Files.Count >= 3 && !SubjectsOf(g).Contains(',')).ToList();
        check("leaflets divide by subject", single.Select(SubjectsOf).Distinct().Count() == 4);
        check("dividing looks only at the files in the group", inside.SelectMany(g => g.Files).All(f => f.Groups.Contains(leaflets.Id)));

        var ofHeart = single.First(g => SubjectsOf(g) == "heart");
        var heart = organiser.Accept(ofHeart, "Heart");
        check("an accepted part is made inside the group and its files move into it",
            heart.Parent == leaflets.Id && ofHeart.Files.All(f => f.Groups.Contains(heart.Id) && !f.Groups.Contains(leaflets.Id) && f.NotGroups.Count == 0));
        check("a file's place elsewhere is kept when its group is divided", favourite.Groups.Contains(favourites.Id));
        check("the other parts stay suggested as they were",
            single.Where(g => g != ofHeart).All(g => organiser.Propose().NewGroups.SelectMany(n => n.All())
                .Any(n => n.Number == g.Number && n.Name == g.Name && n.Files.SequenceEqual(g.Files))));
        foreach (var part in single.Where(g => g != ofHeart).DistinctBy(SubjectsOf))
            organiser.Accept(part);
        check("files outside the group are not affected",
            index.Files.Where(f => elsewhere.Any(e => e.Id == f.Id)).Select(f => (f.Id, string.Join(',', f.Groups))).SequenceEqual(elsewhere));

        // A leaflet that arrives later, put by hand in the larger group.
        System.IO.File.WriteAllText(Path.Combine(newFolder, late), 
            "Is my heartbeat normal? A fluttering heart is common and often harmless. Cut down on coffee and rest. "
            + "See your doctor if your heart races often, and call an ambulance if you also have chest pain or feel faint.");
        updater.Update(index);
        var newcomer = index.Files.Single(f => f.Path == late);
        organiser.Place(newcomer, leaflets);
        organiser.Divide(leaflets);
        var fit = organiser.Propose().Additions.Where(a => a.File == newcomer).ToList();
        check("dividing again suggests the part a new file fits", fit.Count == 1 && fit[0].Group == heart);
        organiser.Accept(newcomer, heart);
        check("accepting it moves the file down", newcomer.Groups.SetEquals([heart.Id]));
        check("a group with nothing to divide says so", organiser.Divide(heart) == (0, 0));

        // Starting again: four letters on different subjects, gathered as a type.
        foreach (var group in index.Groups.ToList()) organiser.Remove(group);
        var letters = organiser.FindOrCreate("Letters");
        foreach (var file in index.Files.Where(f => documents.TryGetValue(f.Path, out var d) && d.Type == "letter").DistinctBy(f => documents[f.Path].Subject).ToList())
            organiser.Place(file, letters);
        organiser.SetBasis(letters, Basis.Type);
        var found = organiser.Propose().Additions.Where(a => a.Group == letters).Select(a => a.File).ToList();
        check("a type of material is learned from four examples on different subjects",
            found.Count(f => documents[f.Path].Type == "letter") >= 8 && found.All(f => documents.TryGetValue(f.Path, out var d) && d.Type == "letter"));

        var thyroid = organiser.FindOrCreate("Thyroid");
        foreach (var file in index.Files.Where(f => documents.TryGetValue(f.Path, out var d) && d.Subject == "thyroid" && d.Type != "letter").Take(5).ToList())
            organiser.Place(file, thyroid);
        organiser.Refresh();
        var twice = organiser.Propose().Additions.GroupBy(a => a.File).Where(g => g.Count() == 2).Select(g => g.Key).ToList();
        check("a file can be suggested for a subject and for a type",
            twice.Count > 0 && twice.All(f => documents[f.Path] is { Subject: "thyroid", Type: "letter" }));
        organiser.Place(twice[0], thyroid, letters);
        check("choosing the subject is not a rejection of the type", twice[0].NotGroups.Count == 0);
    }

    private static bool Refused(Action action)
    {
        try { action(); return false; }
        catch (ArgumentException) { return true; }
    }

    private static string Tree(FileIndex index) =>
        string.Join("|", index.Groups.Select(g => $"{g.Id} {g.Parent} {g.Name}"))
        + string.Join("|", index.Files.Where(f => f.Groups.Count > 0).Select(f => $"{f.Id}:{string.Join(',', f.Groups)}"));

    private static void TestFolderExtra(string root, int count)
    {
        string[] texts =
        [
            "Fry the garlic and onions in butter, then simmer the sauce and season with salt.",
            "Mix flour, eggs and butter into a dough and bake in a hot oven until golden.",
            "Chop the carrots and celery, cover with stock and simmer for an hour. Serve with bread.",
            "Grease the dish, layer the potatoes with cream and garlic, and bake for fifty minutes.",
            "Whisk the eggs with milk, pour over the bread and fry gently in butter on both sides.",
            "Toss the salad leaves in olive oil, lemon and salt, and serve with the roast chicken.",
        ];
        for (var i = 0; i < count; i++)
            System.IO.File.WriteAllText(Path.Combine(root, $"new recipe {i + 1}.txt"), texts[i]);
    }
}
