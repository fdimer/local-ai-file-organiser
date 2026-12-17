using FileOrganiser.Core.Analysis;
using FileOrganiser.Core.Extraction;
using FileOrganiser.Core.Scanning;
using FileOrganiser.Harness;

// Console harness for the core library. Every command here only reads the folder
// it is given, except make-test-folder and selftest, which create a new synthetic
// folder and never touch an existing one.

// So that accented file names print correctly.
Console.OutputEncoding = new System.Text.UTF8Encoding(false);

if (args.Length == 0)
    return Usage();

try
{
    switch (args[0])
    {
        case "make-test-folder" when args.Length == 2:
            TestFolder.Create(args[1]);
            Console.WriteLine($"Created synthetic test folder: {Path.GetFullPath(args[1])}");
            return 0;

        case "scan" when args.Length >= 2:
            return Scan(args[1], Options(args, "--except"), args.Contains("--files"));

        case "text" when args.Length == 2:
            return Text(args[1]);

        case "suggest" when args.Length >= 2:
            return Suggest.Run(args[1], Options(args, "--except"), args.Contains("--counts"));

        case "embed" when args.Length == 2:
            return EmbeddingTest.Report(args[1]);

        case "measure" when args.Length >= 2 && args[1] is ("development" or "heldback" or "heldback2" or "heldback3" or "heldback4"):
            return GroupingTest.Measure(args[1], args.Contains("--tree"));

        case var command when LibraryCommands.Names.Contains(command) && Plain(args).Count >= 2:
            return LibraryCommands.Run(Plain(args), Options(args, "--except"), Options(args, "--store").FirstOrDefault(),
                Options(args, "--name").FirstOrDefault(), args.Contains("--also"), args.Contains("--counts"));

        case "learn" when args.Length >= 2 && args[1] is ("development" or "heldback" or "heldback2" or "heldback3" or "heldback4" or "facets" or "facets2" or "facets3"):
            return args[1].StartsWith("facets") ? LearningTest.MeasureTypes(args[1]) : LearningTest.Measure(args[1], args.Contains("--sweep"));

        case "speed" when args.Length == 1:
            return EmbeddingTest.Speed();

        case "selftest" when args.Length == 2:
            return SelfTest.Run(args[1]);

        default:
            return Usage();
    }
}
catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static int Usage()
{
    Console.WriteLine("""
        File organiser harness

          make-test-folder <new folder>      Create a synthetic folder to develop against.
          scan <folder> [--except <path>]... [--files]
                                             Report what is in a folder. Reads only.
          text <folder>                      Report the text found in each file. Reads only.
          suggest <folder> [--except <path>]... [--counts]
                                             Show the tree of groups that would be proposed. Reads only.
                                             --counts prints numbers without any names.
          embed <folder>                     Embed the documents and show each one's nearest neighbour.
          measure <set> [--tree]  
                                             Score the proposed groups on documents with known answers.
                                             Sets: development, heldback, heldback2, heldback3, heldback4.

          The virtual tree. These remember your decisions in an index kept outside the
          folder; the folder itself is only read. All take --counts and --store <folder>.
          index <folder> [--except <path>]...    Read new and changed files, and show the tree.
          tree <folder>                          Show the tree without looking at the files.
          accept <folder> <S1> [--name <name>]   Confirm a suggested group.
          accept <folder> <group or file>        Confirm the files suggested for a group, or one file.
          reject <folder> <S1 or file>           Turn a suggestion down.
          place <folder> <file> <group> [--also] Put a file in a group, such as Medical/Heart.
                                                 --also keeps it where it is as well.
          rename <folder> <group> <new name>
          move-group <folder> <group> [<group>]  Move a group into another, or to the top.
          divide <folder> <group>                Suggest smaller groups inside a group, by subject.
          about <folder> <group> <type|subject>  Say what a group collects: a type of material, such as
                                                 leaflets, or a subject. A type needs about four examples.
          remove-group <folder> <group>          Remove a group. Its files stay in the index.
          refresh <folder>                       Work the suggested groups out again.
          forget <folder>                        Delete the index of this folder.

          learn <set> [--sweep]              Score the learning: confirm a few files per topic, suggest the rest.
          speed                              Time the embedding model on this computer.
          selftest <new folder>              Create a synthetic folder and check the scanner against it.
        """);
    return 2;
}

// The arguments that are not options or the values of options.
static List<string> Plain(string[] args)
{
    var plain = new List<string>();
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] is "--except" or "--store" or "--name") i++;
        else if (!args[i].StartsWith("--")) plain.Add(args[i]);
    }
    return plain;
}

static List<string> Options(string[] args, string name)
{
    var values = new List<string>();
    for (var i = 0; i < args.Length - 1; i++)
        if (args[i] == name)
            values.Add(args[i + 1]);
    return values;
}

static int Scan(string folder, List<string> exceptions, bool listFiles)
{
    var result = Scanner.Scan(new ScanOptions(folder, exceptions));
    if (!result.Scanned)
    {
        Console.WriteLine($"Not scanned: {result.Refusal}");
        return 1;
    }

    Console.WriteLine($"Root: {result.Root}");
    if (result.RootProject is not null)
        Console.WriteLine($"This folder is itself a {result.RootProject}, so only the documents in it are listed.");
    Console.WriteLine($"Files in scope: {result.Files.Count}   Existing folders: {result.Folders.Count}   " +
                      $"Projects: {result.WholeFolders.Count}   Left out: {result.Skipped.Count}");

    var signals = result.Files.ToDictionary(
        f => f,
        f => CheapAnalysers.All.SelectMany(a => a.Analyse(f)).ToList());

    Table("By kind", signals.Values.Select(s => Property(s, "kind")));
    Table("By extension", signals.Values.Select(s => Property(s, "extension")));
    Table("By existing folder", signals.Values.Select(s => Property(s, "folder")));

    if (result.WholeFolders.Count > 0)
    {
        Console.WriteLine("\nProjects (each one item; the documents inside are listed too)");
        foreach (var whole in result.WholeFolders)
            Console.WriteLine($"  {whole.RelativePath,-28} {whole.Reason}, {whole.FileCount} files");
    }

    if (result.Skipped.Count > 0)
    {
        Console.WriteLine("\nLeft out");
        foreach (var item in result.Skipped)
            Console.WriteLine($"  {item.RelativePath,-28} {item.Reason}");
    }

    if (listFiles)
    {
        Console.WriteLine("\nFiles and their signals");
        foreach (var (file, list) in signals)
        {
            Console.WriteLine($"  {file.RelativePath}");
            foreach (var signal in list)
                Console.WriteLine($"      {signal.Name} = {Describe(signal)}");
        }
    }

    return 0;
}

static int Text(string folder)
{
    var result = Scanner.Scan(new ScanOptions(folder));
    if (!result.Scanned)
    {
        Console.WriteLine($"Not scanned: {result.Refusal}");
        return 1;
    }

    var timer = System.Diagnostics.Stopwatch.StartNew();
    var extracted = result.Files.Select(f => (File: f, Result: TextExtraction.Extract(f))).ToList();
    timer.Stop();

    Console.WriteLine($"Root: {result.Root}");
    Console.WriteLine($"Files: {extracted.Count}   Time: {timer.ElapsedMilliseconds} ms");
    Table("By outcome", extracted.Select(e => e.Result.Status.ToString()));

    Console.WriteLine();
    foreach (var (file, outcome) in extracted.Where(e => e.Result.Status != TextStatus.Unsupported))
    {
        var summary = outcome.Status == TextStatus.Extracted
            ? $"{outcome.Text.Length,6} chars  {Preview(outcome.Text)}"
            : $"{outcome.Status}: {outcome.Detail}";
        Console.WriteLine($"  {file.RelativePath,-48} {summary}");
    }
    return 0;
}

static string Preview(string text)
{
    var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    return line.Length > 50 ? line[..50] + "..." : line;
}

static string Property(List<Signal> signals, string name) =>
    signals.OfType<PropertySignal>().First(s => s.Name == name).Value;

static string Describe(Signal signal) => signal switch
{
    PropertySignal p => p.Value,
    TextSignal t => t.Text,
    VectorSignal v => $"vector of {v.Values.Length}",
    _ => "",
};

static void Table(string title, IEnumerable<string> values)
{
    Console.WriteLine($"\n{title}");
    foreach (var group in values.GroupBy(v => v).OrderByDescending(g => g.Count()).ThenBy(g => g.Key))
        Console.WriteLine($"  {group.Key,-28} {group.Count(),4}");
}
