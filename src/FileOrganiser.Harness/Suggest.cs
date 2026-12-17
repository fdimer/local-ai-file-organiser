using System.Diagnostics;
using FileOrganiser.Core.Analysis;
using FileOrganiser.Core.Embedding;
using FileOrganiser.Core.Grouping;
using FileOrganiser.Core.Scanning;

namespace FileOrganiser.Harness;

/// <summary>
/// Prints the tree of groups that would be proposed for a real folder. Reads only: it moves
/// nothing and writes nothing to disk.
/// </summary>
public static class Suggest
{
    /// <param name="countsOnly">
    /// Print numbers only, with no file names, folder names or words from the files, so
    /// that the result can be shared without revealing what the files are.
    /// </param>
    public static int Run(string folder, IReadOnlyList<string> exceptions, bool countsOnly)
    {
        var scan = Scanner.Scan(new ScanOptions(folder, exceptions));
        if (!scan.Scanned)
        {
            Console.WriteLine($"Not scanned: {scan.Refusal}");
            return 1;
        }
        if (EmbeddingTest.FindModel() is not { } model)
        {
            Console.WriteLine("Model files not found. See HANDOVER.md.");
            return 1;
        }

        using var embedder = new TextEmbedder(model);
        var analyser = new TextAnalyser(embedder);
        var documents = new List<(FileEntry File, string Text, float[] Vector)>();
        var unread = new List<(FileEntry File, string Status)>();

        var timer = Stopwatch.StartNew();
        for (var i = 0; i < scan.Files.Count; i++)
        {
            var file = scan.Files[i];
            List<Signal> signals;
            try
            {
                signals = analyser.Analyse(file).ToList();
            }
            catch (Exception e) when (e is not (OutOfMemoryException or DllNotFoundException))
            {
                // One odd file must not stop the run. The kind of error is safe to show;
                // its message might quote the file, so it is left out.
                signals = [new PropertySignal("text-status", $"error {e.GetType().Name}")];
            }
            var text = signals.OfType<TextSignal>().FirstOrDefault()?.Text;
            var vector = signals.OfType<VectorSignal>().FirstOrDefault(s => s.Name == "text-vector")?.Values;
            if (text is not null && vector is not null)
                documents.Add((file, text, vector));
            else
                unread.Add((file, signals.OfType<PropertySignal>().First(s => s.Name == "text-status").Value));

            // Progress goes to the error stream, so a saved report holds only the report.
            if (!Console.IsErrorRedirected)
                Console.Error.Write($"\rReading {i + 1} of {scan.Files.Count}");
        }
        if (!Console.IsErrorRedirected)
            Console.Error.WriteLine();

        var vectors = documents.Select(d => d.Vector).ToList();
        var texts = documents.Select(d => d.Text).ToList();
        var tree = GroupTree.Build(vectors);

        // Built in memory first, so that the time shown includes finding the names.
        var lines = new List<string>();
        Describe(tree.Groups, Enumerable.Range(0, documents.Count).ToList(), 0, "");
        timer.Stop();

        Console.WriteLine("Suggestions only. Nothing has been moved or changed.\n");
        if (!countsOnly)
            Console.WriteLine($"Root: {scan.Root}");
        if (scan.RootProject is not null)
            Console.WriteLine($"This folder is itself a {scan.RootProject}, so only the documents in it are listed.");
        Console.WriteLine($"Files: {scan.Files.Count}   With readable text: {documents.Count}   " +
                          $"Time: {timer.Elapsed.TotalSeconds:0} s");

        if (tree.Groups.Count == 0)
            Console.WriteLine("\nNo clear groups were found, so none are suggested.");
        foreach (var line in lines)
            Console.WriteLine(line);

        Section("No suggestion (readable, but fits no group clearly)",
            tree.Ungrouped.Select(i => documents[i].File.RelativePath));

        foreach (var group in unread.GroupBy(u => u.Status).OrderByDescending(g => g.Count()))
            Section(group.Key switch
            {
                "unsupported" => "Not grouped yet: no reader for this kind of file",
                "no text" => "Not grouped yet: no text inside, such as a scan",
                "failed" => "Could not be read: damaged, locked, protected or too large",
                var s when s.StartsWith("error ") => $"Skipped because of a fault in this program ({s[6..]})",
                _ => "Not grouped: no usable text",
            }, group.Select(u => u.File.RelativePath));

        Section("Projects, each one item", scan.WholeFolders.Select(w => $"{w.RelativePath}  ({w.Reason})"));
        foreach (var group in scan.Skipped.GroupBy(s => s.Reason))
            Section($"Left out: {group.Key}", group.Select(s => s.RelativePath));
        return 0;

        // Groups side by side are named against each other and the files around them, so the
        // names say what sets each apart within its parent.
        void Describe(IReadOnlyList<TreeGroup> groups, IReadOnlyList<int> around, int depth, string number)
        {
            if (groups.Count == 0) return;
            var place = around.Select((item, at) => (item, at)).ToDictionary(p => p.item, p => p.at);
            var names = countsOnly ? null : GroupNamer.Name(
                groups.Select(g => (IReadOnlyList<int>)g.Items.Select(i => place[i]).ToList()).ToList(),
                around.Select(i => texts[i]).ToList(),
                around.Select(i => vectors[i]).ToList(),
                embedder.Embed);

            var indent = new string(' ', depth * 4);
            for (var g = 0; g < groups.Count; g++)
            {
                var label = number + (g + 1);
                if (depth == 0) lines.Add("");
                lines.Add($"{indent}{(names is null ? $"Group {label}" : names[g])}: {groups[g].Items.Count}");
                Describe(groups[g].Children, groups[g].Items, depth + 1, label + ".");
                if (!countsOnly)
                    lines.AddRange(groups[g].Loose.Select(i => $"{indent}    {documents[i].File.RelativePath}"));
            }
        }

        void Section(string title, IEnumerable<string> lines)
        {
            var list = lines.ToList();
            if (list.Count == 0) return;
            Console.WriteLine($"\n{title}: {list.Count}");
            if (countsOnly) return;
            foreach (var line in list)
                Console.WriteLine($"    {line}");
        }
    }
}
