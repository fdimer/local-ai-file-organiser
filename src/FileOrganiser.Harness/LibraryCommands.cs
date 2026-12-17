using FileOrganiser.Core.Analysis;
using FileOrganiser.Core.Embedding;
using FileOrganiser.Core.Library;
using FileOrganiser.Core.Scanning;

namespace FileOrganiser.Harness;

/// <summary>
/// The virtual tree from the command line, until there is a window. These commands write
/// only to the index, which is kept outside the folder; the folder itself is only read.
/// </summary>
public static class LibraryCommands
{
    /// <summary>Change the number when the way text is read changes, so that files are read again.</summary>
    public const string Reader = "bge-small-en-v1.5/2";

    public static readonly string[] Names =
        ["index", "tree", "accept", "reject", "place", "rename", "move-group", "remove-group", "divide", "about", "refresh", "forget"];

    /// <param name="args">The command, the folder, then what the command needs, without options.</param>
    public static int Run(IReadOnlyList<string> args, IReadOnlyList<string> exceptions, string? storeFolder, string? name, bool also, bool countsOnly)
    {
        var store = new IndexStore(storeFolder);
        var root = PathText.Normalise(args[1]);
        var index = store.Load(root);

        if (args[0] == "forget")
        {
            foreach (var path in new[] { store.PathFor(root), store.PathFor(root) + ".bak", store.PathFor(root) + ".new" })
                File.Delete(path);
            Console.WriteLine("The index of this folder has been deleted. The folder itself was not touched.");
            return 0;
        }

        if (EmbeddingTest.FindModel() is not { } model)
        {
            Console.WriteLine("Model files not found. See HANDOVER.md.");
            return 1;
        }
        using var embedder = new TextEmbedder(model);

        if (args[0] == "index")
        {
            index ??= new FileIndex { Root = root };
            index.Exceptions.AddRange(exceptions.Except(index.Exceptions, StringComparer.OrdinalIgnoreCase));
            var report = new IndexUpdater(new TextAnalyser(embedder), Reader).Update(index, (done, of) =>
            {
                if (!Console.IsErrorRedirected) Console.Error.Write($"\rChecking {done} of {of}");
                // Reading is slow, so keep what has been read if the program is stopped.
                if (done % 200 == 0) store.Save(index);
            });
            if (!Console.IsErrorRedirected) Console.Error.WriteLine();
            if (report.Refusal is not null)
            {
                Console.WriteLine($"Not scanned: {report.Refusal}");
                return 1;
            }
            var updated = new Organiser(index, embedder.Embed);
            updated.Propose();
            store.Save(index);
            if (report.RootProject is not null)
                Console.WriteLine($"This folder is itself a {report.RootProject}, so only the documents in it are listed.");
            Console.WriteLine($"Unchanged {report.Unchanged}, new {report.Added}, changed {report.Changed}, " +
                              $"moved {report.Moved}, not found {report.Missing}, left out {report.Skipped.Count}.");
            Show(updated, countsOnly);
            return 0;
        }

        if (index is null)
        {
            Console.WriteLine("This folder has no index yet. Run the index command first.");
            return 1;
        }

        var organiser = new Organiser(index, embedder.Embed);
        if (args[0] != "tree")
        {
            try
            {
                Console.WriteLine(Decide(organiser, args, name, also));
            }
            catch (ArgumentException e)
            {
                Console.WriteLine(e.Message);
                return 1;
            }
            store.Save(index);
        }
        Show(organiser, countsOnly);
        return 0;
    }

    private static string Decide(Organiser organiser, IReadOnlyList<string> args, string? name, bool also)
    {
        string Arg(int i) => i < args.Count ? args[i] : throw new ArgumentException("Something is missing from the command.");
        if (args[0] == "refresh")
        {
            organiser.Refresh();
            organiser.Propose();
            return "The suggestions have been worked out again.";
        }
        ConfirmedGroup Group(string path) => organiser.Find(path) ?? throw new ArgumentException($"There is no group '{path}'.");
        var proposal = organiser.Propose();
        var proposed = proposal.NewGroups.SelectMany(g => g.All()).FirstOrDefault(g => Same(g.Number, Arg(2)));
        IndexedFile File(string path) =>
            organiser.Index.Files.FirstOrDefault(f => Same(f.Path, path)) ?? throw new ArgumentException($"There is no suggestion or file '{path}'.");
        List<ConfirmedGroup> AllFor(IndexedFile file) => proposal.Additions.Where(a => a.File == file).Select(a => a.Group).ToList();
        // A file may be suggested for a subject and for a type; then the group must be named.
        ConfirmedGroup OneFor(IndexedFile file) => AllFor(file) switch
        {
            [] => throw new ArgumentException("No group is suggested for that file."),
            var all when args.Count > 3 => all.FirstOrDefault(g => g == Group(args[3]))
                ?? throw new ArgumentException($"That file is not suggested for '{args[3]}'."),
            [var single] => single,
            var all => throw new ArgumentException("Suggested for more than one group. Add one of these to the command: "
                + string.Join(", ", all.Select(organiser.PathOf))),
        };

        switch (args[0])
        {
            case "accept" when proposed is not null:
                return $"Confirmed: {organiser.PathOf(organiser.Accept(proposed, name))}";

            // The name of a confirmed group accepts every file suggested for it or the groups in it.
            case "accept" when organiser.Find(Arg(2)) is { } group:
                var within = organiser.Index.Within(group.Id);
                var files = proposal.Additions.Where(a => within.Contains(a.Group.Id)).ToList();
                foreach (var (file, to) in files) organiser.Accept(file, to);
                return $"Confirmed {files.Count} files in {organiser.PathOf(group)}";

            case "accept":
                var one = File(Arg(2));
                var suggested = OneFor(one);
                organiser.Accept(one, suggested);
                return $"Confirmed in {organiser.PathOf(suggested)}";

            case "reject" when proposed is not null:
                organiser.Reject(proposed);
                return $"Turned down: {proposed.Name}";

            case "reject":
                var unwanted = File(Arg(2));
                var from = OneFor(unwanted);
                organiser.Reject(unwanted, from);
                return $"Turned down: {organiser.PathOf(from)}";

            case "place":
                var moving = File(Arg(2));
                var target = organiser.FindOrCreate(Arg(3));
                organiser.Place(moving, target, AllFor(moving).FirstOrDefault(g => g.Basis == target.Basis), also);
                return $"Placed in {organiser.PathOf(target)}";

            case "rename":
                var renamed = Group(Arg(2));
                organiser.Rename(renamed, Arg(3));
                return $"Renamed: {organiser.PathOf(renamed)}";

            case "move-group":
                var moved = Group(Arg(2));
                organiser.Move(moved, args.Count > 3 ? Group(args[3]) : null);
                return $"Moved: {organiser.PathOf(moved)}";

            case "about":
                var described = Group(Arg(2));
                organiser.SetBasis(described, Arg(3).ToLowerInvariant() switch
                {
                    "type" => Basis.Type,
                    "subject" => Basis.Subject,
                    _ => throw new ArgumentException("Say either type or subject."),
                });
                organiser.Propose();
                return $"{organiser.PathOf(described)} now collects files by {Arg(3).ToLowerInvariant()}.";

            case "divide":
                var divided = Group(Arg(2));
                var (newGroups, fits) = organiser.Divide(divided);
                return newGroups + fits == 0
                    ? $"No clear smaller groups were found in {organiser.PathOf(divided)}. Each needs at least three files."
                    : $"Suggested in {organiser.PathOf(divided)}: {newGroups} new groups, and {fits} files for groups already there.";

            case "remove-group":
                var removed = Group(Arg(2));
                organiser.Remove(removed);
                return $"Removed the group {removed.Name}. Its files can be suggested again.";

            default:
                throw new ArgumentException("Unknown command.");
        }
    }

    private static void Show(Organiser organiser, bool countsOnly)
    {
        var index = organiser.Index;
        var proposal = organiser.Propose();
        var number = 0;

        Console.WriteLine("\nYOUR TREE");
        if (index.Groups.Count == 0) Console.WriteLine("  Nothing confirmed yet.");
        Confirmed(null, 1);

        if (proposal.NewGroups.Any(g => g.Within is null))
        {
            Console.WriteLine("\nSUGGESTED NEW GROUPS");
            foreach (var group in proposal.NewGroups.Where(g => g.Within is null)) Suggested(group, 1);
        }
        Section("No suggestion", proposal.Unplaced.Where(f => f.Vector is not null));
        Section("Projects, not placed", proposal.Unplaced.Where(f => f.IsFolder));
        Section("No readable text, not placed", proposal.Unplaced.Where(f => f.Vector is null && !f.IsFolder));
        Section("Not found", index.Files.Where(f => f.Presence == Presence.Missing));

        void Line(int depth, string text) => Console.WriteLine(new string(' ', depth * 2) + text);

        void Confirmed(int? parent, int depth)
        {
            foreach (var group in index.ChildrenOf(parent))
            {
                var files = index.Files.Where(f => f.Groups.Contains(group.Id) && f.Presence != Presence.LeftOut).ToList();
                var within = index.Within(group.Id);
                var total = index.Files.Count(f => f.Presence != Presence.LeftOut && f.Groups.Overlaps(within));
                var extra = proposal.Additions.Where(a => a.Group == group).Select(a => a.File).ToList();
                Line(depth, $"{(countsOnly ? $"Group {++number}" : group.Name)}{(group.Basis == Basis.Type ? " (type)" : "")}: {total}" +
                            (extra.Count > 0 ? $", and {extra.Count} suggested" : ""));
                Confirmed(group.Id, depth + 1);
                var dividing = proposal.NewGroups.Where(g => g.Within == group.Id).ToList();
                foreach (var suggestion in dividing) Suggested(suggestion, depth + 1, "? ");
                var moving = dividing.SelectMany(g => g.Files)
                    .Concat(proposal.Additions.Where(a => a.File.Groups.Contains(group.Id)).Select(a => a.File)).ToHashSet();
                if (countsOnly) continue;
                foreach (var file in files.Where(f => !moving.Contains(f)))
                    Line(depth + 1, file.Path + (file.Presence == Presence.Missing ? "  (not found)" : ""));
                foreach (var file in extra)
                    Line(depth + 1, $"? {file.Path}");
            }
        }

        void Suggested(ProposedGroup group, int depth, string mark = "")
        {
            Line(depth, $"{mark}{group.Number}{(countsOnly ? "" : " " + group.Name)}: {group.Files.Count}");
            foreach (var child in group.Children) Suggested(child, depth + 1);
            if (countsOnly) return;
            foreach (var file in group.Loose) Line(depth + 1, file.Path);
        }

        void Section(string title, IEnumerable<IndexedFile> files)
        {
            var list = files.ToList();
            if (list.Count == 0) return;
            Console.WriteLine($"\n{title}: {list.Count}");
            if (countsOnly) return;
            foreach (var file in list) Line(1, file.Path);
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
