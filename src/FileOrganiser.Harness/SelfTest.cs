using FileOrganiser.Core.Analysis;
using FileOrganiser.Core.Scanning;

namespace FileOrganiser.Harness;

/// <summary>
/// Checks the scanner against a freshly made synthetic folder.
/// The folder is left in place afterwards so the result can be inspected.
/// </summary>
public static class SelfTest
{
    public static int Run(string newFolder)
    {
        TestFolder.Create(newFolder);
        var root = Path.GetFullPath(newFolder);
        var before = Listing(root);

        var failures = 0;
        void Check(string what, bool passed)
        {
            Console.WriteLine($"  {(passed ? "pass" : "FAIL")}  {what}");
            if (!passed) failures++;
        }

        var result = Scanner.Scan(new ScanOptions(root));
        Check("the test folder is scanned", result.Scanned);
        Check($"{TestFolder.ExpectedFiles} files are in scope", result.Files.Count == TestFolder.ExpectedFiles);
        Check($"{TestFolder.ExpectedWholeFolders} folders are kept whole",
            result.WholeFolders.Count == TestFolder.ExpectedWholeFolders);
        Check("no file inside a whole folder is listed",
            !result.Files.Any(f => result.WholeFolders.Any(w => PathText.SameOrInside(f.FullPath, w.FullPath))));
        Check("the git repository is recognised",
            result.WholeFolders.Any(w => w.RelativePath == "tool-repo" && w.Reason == "git repository" && w.FileCount == 3));
        Check("the hidden file is left out",
            result.Skipped.Count(s => s.Reason == "hidden or system item") == TestFolder.ExpectedHidden);
        Check("the empty folder is recorded", result.Folders.Contains("Empty folder"));
        Check("deep nesting is followed",
            result.Files.Any(f => f.RelativePath == @"Old stuff\misc\deeper\still deeper\pancakes.txt"));

        var excepted = Scanner.Scan(new ScanOptions(root, ["Music", @"Old stuff\misc\hotel booking.txt"]));
        Check("a folder exception removes its files",
            !excepted.Files.Any(f => f.RelativePath.StartsWith(@"Music\")));
        Check("a file exception removes that file only",
            excepted.Files.Count == TestFolder.ExpectedFiles - 4 - 1);

        Check("a whole drive is refused", !Scanner.Scan(new ScanOptions(Path.GetPathRoot(root)!)).Scanned);
        Check("the Windows folder is refused",
            !Scanner.Scan(new ScanOptions(Environment.GetFolderPath(Environment.SpecialFolder.Windows))).Scanned);
        Check("the user profile is refused",
            !Scanner.Scan(new ScanOptions(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))).Scanned);
        Check("a git repository as the root is refused",
            !Scanner.Scan(new ScanOptions(Path.Combine(root, "tool-repo"))).Scanned);
        Check("a folder that does not exist is refused",
            !Scanner.Scan(new ScanOptions(Path.Combine(root, "nowhere"))).Scanned);

        var invoice = result.Files.First(f => f.RelativePath == @"Work\Invoices\invoice-2025-01.txt");
        var signals = CheapAnalysers.All.SelectMany(a => a.Analyse(invoice)).ToList();
        Check("kind is read from the extension",
            signals.OfType<PropertySignal>().Any(s => s is { Name: "kind", Value: "document" }));
        Check("the year is read from the name",
            signals.OfType<PropertySignal>().Any(s => s is { Name: "name-year", Value: "2025" }));
        Check("the existing folder is reported",
            signals.OfType<PropertySignal>().Any(s => s is { Name: "folder", Value: @"Work\Invoices" }));

        var camel = result.Files.First(f => f.Name == "AnzacBiscuits.md");
        Check("name words are split",
            new NameAnalyser().Analyse(camel).OfType<TextSignal>().Any(s => s.Text == "anzac biscuits"));

        var after = Listing(root);
        Check("scanning changed nothing on disk", before.SequenceEqual(after));
        foreach (var line in before.Except(after).Select(l => "was: " + l).Concat(after.Except(before).Select(l => "now: " + l)))
            Console.WriteLine($"        {line}");

        Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) failed.");
        Console.WriteLine($"Test folder left at: {root}");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// Every path under the root, with size and modified time for files, to detect any change.
    /// Folder times are left out: Windows settles them a moment after the files inside
    /// are created, so they differ between two readings even when nothing has happened.
    /// </summary>
    private static List<string> Listing(string root) =>
        new DirectoryInfo(root)
            .EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Select(e => e is FileInfo f ? $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}|{f.Attributes}" : e.FullName)
            .Order(StringComparer.Ordinal)
            .ToList();
}
