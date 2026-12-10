using System.Text.RegularExpressions;
using FileOrganiser.Core.Scanning;

namespace FileOrganiser.Core.Analysis;

/// <summary>
/// The cheap signals: evidence that needs no model and no look inside the file.
/// These also form the baseline the embedding approach has to beat.
/// </summary>
public static class CheapAnalysers
{
    public static IReadOnlyList<IAnalyser> All { get; } =
        [new ExtensionAnalyser(), new NameAnalyser(), new FolderAnalyser()];
}

/// <summary>Reports the extension and the broad kind of file it implies.</summary>
public sealed class ExtensionAnalyser : IAnalyser
{
    private static readonly Dictionary<string, string> Kinds = Build(
        ("document", ".pdf .doc .docx .odt .rtf .txt .md .tex .pages .sletter"),
        ("spreadsheet", ".xls .xlsx .ods .csv .tsv"),
        ("presentation", ".ppt .pptx .odp .key"),
        ("image", ".jpg .jpeg .png .gif .bmp .tif .tiff .webp .heic .svg .raw"),
        ("audio", ".mp3 .wav .flac .ogg .m4a .aac .mid .midi"),
        ("video", ".mp4 .mov .avi .mkv .wmv .webm"),
        ("archive", ".zip .7z .rar .tar .gz"),
        ("code", ".cs .py .js .ts .c .cpp .h .java .rs .go .html .css .json .xml .yml .yaml .sh .ps1"),
        ("program", ".exe .msi .msix .dll .bat .cmd"));

    public string Name => "extension";

    public IEnumerable<Signal> Analyse(FileEntry file)
    {
        yield return new PropertySignal("extension", file.Extension.Length > 0 ? file.Extension : "(none)");
        yield return new PropertySignal("kind", KindOf(file.Extension));
    }

    public static string KindOf(string extension) =>
        Kinds.GetValueOrDefault(extension, "other");

    private static Dictionary<string, string> Build(params (string Kind, string Extensions)[] groups)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (kind, extensions) in groups)
            foreach (var extension in extensions.Split(' '))
                map[extension] = kind;
        return map;
    }
}

/// <summary>Reports the words in the file name, and a year if the name carries one.</summary>
public sealed partial class NameAnalyser : IAnalyser
{
    public string Name => "name";

    public IEnumerable<Signal> Analyse(FileEntry file)
    {
        var stem = Path.GetFileNameWithoutExtension(file.Name);

        var words = WordPattern().Matches(CamelBoundary().Replace(stem, " "))
            .Select(m => m.Value.ToLowerInvariant())
            .Where(w => w.Length > 1)
            .ToList();
        if (words.Count > 0)
            yield return new TextSignal("name-words", string.Join(' ', words));

        var year = YearPattern().Match(stem);
        if (year.Success)
            yield return new PropertySignal("name-year", year.Value);
    }

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex WordPattern();

    [GeneratedRegex(@"(?<=\p{Ll})(?=\p{Lu})")]
    private static partial Regex CamelBoundary();

    [GeneratedRegex(@"(?<!\d)(19|20)\d{2}(?!\d)")]
    private static partial Regex YearPattern();
}

/// <summary>
/// Reports the folder the file already sits in. Files someone grouped by hand
/// are the best free labels available before any decision has been recorded.
/// </summary>
public sealed class FolderAnalyser : IAnalyser
{
    public string Name => "folder";

    public IEnumerable<Signal> Analyse(FileEntry file)
    {
        var folder = file.RelativeFolder;
        yield return new PropertySignal("folder", folder.Length > 0 ? folder : "(root)");
    }
}
