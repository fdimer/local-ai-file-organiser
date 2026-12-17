namespace FileOrganiser.Core.Scanning;

/// <summary>What to scan: one root folder, minus the user's exceptions.</summary>
/// <param name="Root">The folder the user chose.</param>
/// <param name="Exceptions">Files or folders to leave alone. Absolute, or relative to the root.</param>
public sealed record ScanOptions(string Root, IReadOnlyList<string> Exceptions)
{
    public ScanOptions(string root) : this(root, []) { }
}

/// <summary>One file that is in scope for organising.</summary>
public sealed record FileEntry(
    string FullPath,
    string RelativePath,
    string Extension,
    long Size,
    DateTime CreatedUtc,
    DateTime ModifiedUtc)
{
    public string Name => Path.GetFileName(FullPath);

    /// <summary>The folder the file sits in, relative to the root. Empty for the root itself.</summary>
    public string RelativeFolder => Path.GetDirectoryName(RelativePath) ?? "";
}

/// <summary>
/// A folder whose files depend on each other (a git repository, a code project, a website).
/// It is one item, to be moved whole if at all. The documents inside are also listed as
/// files, so that they can be found by topic, but its other files are not.
/// </summary>
public sealed record WholeFolder(
    string FullPath,
    string RelativePath,
    string Reason,
    int FileCount,
    long TotalSize);

/// <summary>Something the scan saw and deliberately left out, with the reason.</summary>
public sealed record SkippedItem(string RelativePath, string Reason);

/// <summary>Everything one scan found. A scan only reads; it changes nothing on disk.</summary>
public sealed record ScanResult(
    string Root,
    string? Refusal,
    IReadOnlyList<FileEntry> Files,
    IReadOnlyList<string> Folders,
    IReadOnlyList<WholeFolder> WholeFolders,
    IReadOnlyList<SkippedItem> Skipped)
{
    /// <summary>What kind of project the root itself is, or null. Only its documents are listed.</summary>
    public string? RootProject { get; init; }

    /// <summary>True when the root was acceptable and was scanned.</summary>
    public bool Scanned => Refusal is null;

    public static ScanResult Refused(string root, string reason) =>
        new(root, reason, [], [], [], []);
}
