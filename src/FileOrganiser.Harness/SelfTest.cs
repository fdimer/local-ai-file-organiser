using FileOrganiser.Core.Analysis;
using FileOrganiser.Core.Extraction;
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
        Check($"{TestFolder.ExpectedWholeFolders} projects are recognised",
            result.WholeFolders.Count == TestFolder.ExpectedWholeFolders);
        Check("only the documents inside projects are listed",
            result.Files.Where(f => result.WholeFolders.Any(w => PathText.SameOrInside(f.FullPath, w.FullPath)))
                .Select(f => f.RelativePath).SequenceEqual([@"CodeProject\docs\design notes.docx", @"tool-repo\README.md"]));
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

        // A junction back to the folder itself: following it would never end.
        var junction = Path.Combine(root, "loop");
        using (var make = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                   "cmd.exe", $"/c mklink /J \"{junction}\" \"{root}\"") { RedirectStandardOutput = true })!)
            make.WaitForExit();
        var looped = Scanner.Scan(new ScanOptions(root));
        Check("a link to another folder is not followed",
            Directory.Exists(junction) && looped.Files.Count == TestFolder.ExpectedFiles
            && looped.Skipped.Any(s => s is { RelativePath: "loop", Reason: "link to another location" }));
        Directory.Delete(junction);

        Check("a whole drive is refused", !Scanner.Scan(new ScanOptions(Path.GetPathRoot(root)!)).Scanned);
        Check("the Windows folder is refused",
            !Scanner.Scan(new ScanOptions(Environment.GetFolderPath(Environment.SpecialFolder.Windows))).Scanned);
        Check("the user profile is refused",
            !Scanner.Scan(new ScanOptions(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))).Scanned);
        Check("a project can be the root, and only its documents are listed",
            Scanner.Scan(new ScanOptions(Path.Combine(root, "tool-repo"))) is { Scanned: true, RootProject: "git repository", Files: [{ RelativePath: "README.md" }] });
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

        ExtractionResult Read(string relative, int maxChars = TextExtraction.DefaultMaxChars) =>
            TextExtraction.Extract(result.Files.First(f => f.RelativePath == relative), maxChars);

        Check("plain text is read", Read("lasagne.txt") is { Status: TextStatus.Extracted, Text.Length: > 100 });
        Check("old Windows text is read with its accents",
            Read("old notes latin1.txt").Text.StartsWith("Café menu and crème brûlée"));
        Check("a Word document is read, one line per paragraph",
            Read("Letter about travel insurance.docx") is { Status: TextStatus.Extracted } w && w.Text.Split('\n').Length == 4);
        Check("a PDF with text is read",
            Read("Tax summary 2024.pdf") is { Status: TextStatus.Extracted } p && p.Text.Contains("tax", StringComparison.OrdinalIgnoreCase));
        Check("a PDF without text is reported as a probable scan",
            Read("scan0001.pdf").Status == TextStatus.NoText);
        Check("a damaged PDF is reported, not fatal", Read("broken.pdf").Status == TextStatus.Failed);
        Check("a picture is unsupported for now", Read("IMG_2041.jpg").Status == TextStatus.Unsupported);
        Check("long text is cut at the limit and flagged",
            Read("lasagne.txt", 20) is { Truncated: true, Text.Length: <= 20 });
        Check("the text analyser flags the scan",
            new TextAnalyser().Analyse(result.Files.First(f => f.Name == "scan0001.pdf"))
                .OfType<PropertySignal>().Any(s => s is { Name: "scanned", Value: "yes" }));

        Check("a word divided across lines is rejoined",
            TextCleaner.Clean("a sym\uFFFE\r\nphony") == "a symphony");
        Check("half characters are removed and whole ones kept",
            TextCleaner.Clean("a\uD83Db\uDE00c \U0001F600 \uD83D") == "a b c \U0001F600  ");

        EmbeddingTest.Check(Check, result);
        GroupingTest.Check(Check);
        LibraryTest.Check(Check, root + "-library");
        LibraryTest.CheckDividing(Check, root + "-divide");

        var full = Captured(() => Suggest.Run(root, [], countsOnly: false));
        Check("suggestions account for every file in scope",
            result.Files.All(f => full.Split('\n').Count(l => l.Trim() == f.RelativePath) == 1));
        var counts = Captured(() => Suggest.Run(root, [], countsOnly: true));
        Check("the counts-only report names no file or folder",
            counts.Contains("Files:") && !counts.Contains(root)
            && !result.Files.Any(f => counts.Contains(Path.GetFileNameWithoutExtension(f.Name), StringComparison.OrdinalIgnoreCase))
            && !result.WholeFolders.Any(w => counts.Contains(w.RelativePath, StringComparison.OrdinalIgnoreCase)));

        var after = Listing(root);
        Check("scanning and reading changed nothing on disk", before.SequenceEqual(after));
        foreach (var line in before.Except(after).Select(l => "was: " + l).Concat(after.Except(before).Select(l => "now: " + l)))
            Console.WriteLine($"        {line}");

        Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) failed.");
        Console.WriteLine($"Test folder left at: {root}");
        return failures == 0 ? 0 : 1;
    }

    private static string Captured(Func<int> command)
    {
        var console = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try { command(); }
        finally { Console.SetOut(console); }
        return writer.ToString();
    }

    private const FileAttributes Kept = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive;

    /// <summary>
    /// Every path under the root, with size and modified time for files, to detect any change.
    /// Folder times are left out: Windows settles them a moment after the files inside
    /// are created, so they differ between two readings even when nothing has happened.
    /// OneDrive also adds marks of its own to files while it synchronises them.
    /// </summary>
    private static List<string> Listing(string root) =>
        new DirectoryInfo(root)
            .EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Select(e => e is FileInfo f ? $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}|{f.Attributes & Kept}" : e.FullName)
            .Order(StringComparer.Ordinal)
            .ToList();
}
