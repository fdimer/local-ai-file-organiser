namespace FileOrganiser.Core.Scanning;

/// <summary>
/// Stage 1 of the pipeline: lists what is under the chosen root.
/// It reads folder listings and file properties only. It never opens a file,
/// never follows a link out of the root, and never changes anything on disk.
/// </summary>
public static class Scanner
{
    public const string InCloud = "stored in the cloud, not on this computer";

    // Files kept in the cloud and not downloaded. Opening one would fetch it over
    // the network, which this program must never cause.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
    private const FileAttributes CloudOnly = FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess;

    public static ScanResult Scan(ScanOptions options)
    {
        var refusal = RootGuard.Check(options.Root);
        if (refusal is not null)
            return ScanResult.Refused(options.Root, refusal);

        var root = PathText.Normalise(options.Root);

        var rootProject = WholeFolderRules.Detect(root);

        var exceptions = options.Exceptions
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => PathText.Normalise(Path.IsPathRooted(e) ? e : Path.Combine(root, e)))
            .ToList();

        var files = new List<FileEntry>();
        var folders = new List<string>();
        var whole = new List<WholeFolder>();
        var skipped = new List<SkippedItem>();

        // Each folder still to read, whether it is part of a project, and whether that
        // project is listed as an item. The root never is: it is what the user chose.
        var pending = new Stack<(string Folder, bool InProject, bool InItem)>();
        pending.Push((root, rootProject is not null, false));

        while (pending.Count > 0)
        {
            var (folder, inProject, inItem) = pending.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(folder).EnumerateFileSystemInfos().ToList();
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                skipped.Add(new SkippedItem(Relative(root, folder), "could not be read"));
                continue;
            }

            foreach (var entry in entries)
            {
                var relative = Relative(root, entry.FullName);
                var attributes = entry.Attributes;

                // Not reported as left out: a project can hold many thousands of these.
                if (inProject && (entry is DirectoryInfo
                        ? WholeFolderRules.IsGenerated(entry.Name)
                        : !WholeFolderRules.ListsInside(entry.Name)))
                    continue;

                if (IsLink(entry))
                {
                    skipped.Add(new SkippedItem(relative, "link to another location"));
                    continue;
                }
                if (exceptions.Any(x => PathText.SameOrInside(entry.FullName, x)))
                {
                    skipped.Add(new SkippedItem(relative, "excluded by the user"));
                    continue;
                }
                if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                {
                    skipped.Add(new SkippedItem(relative, "hidden or system item"));
                    continue;
                }

                if (entry is DirectoryInfo directory)
                {
                    // A project within an item is part of that item.
                    var reason = inItem ? null : WholeFolderRules.Detect(directory.FullName);
                    if (reason is not null)
                    {
                        var (count, size) = Measure(directory);
                        whole.Add(new WholeFolder(directory.FullName, relative, reason, count, size));
                        pending.Push((directory.FullName, true, true));
                    }
                    else
                    {
                        if (!inProject) folders.Add(relative);
                        pending.Push((directory.FullName, inProject, inItem));
                    }
                }
                else if (entry is FileInfo file)
                {
                    if ((attributes & CloudOnly) != 0)
                    {
                        skipped.Add(new SkippedItem(relative, InCloud));
                        continue;
                    }
                    files.Add(new FileEntry(
                        file.FullName,
                        relative,
                        file.Extension.ToLowerInvariant(),
                        file.Length,
                        file.CreationTimeUtc,
                        file.LastWriteTimeUtc));
                }
            }
        }

        return new ScanResult(
            root,
            null,
            files.OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase).ToList(),
            folders.Order(StringComparer.OrdinalIgnoreCase).ToList(),
            whole.OrderBy(w => w.RelativePath, StringComparer.OrdinalIgnoreCase).ToList(),
            skipped.OrderBy(s => s.RelativePath, StringComparer.OrdinalIgnoreCase).ToList())
        {
            RootProject = rootProject,
        };
    }

    /// <summary>
    /// True for symbolic links and junctions, which lead somewhere else. Windows marks other
    /// things the same way, OneDrive's files among them while they are being synchronised;
    /// those have no target, and are ordinary files.
    /// </summary>
    public static bool IsLink(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReparsePoint) == 0) return false;
        try { return entry.LinkTarget is not null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Cannot be told apart, so do not follow it.
            return true;
        }
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path);

    /// <summary>Counts the files in a whole folder without following links.</summary>
    private static (int Count, long Size) Measure(DirectoryInfo folder)
    {
        var count = 0;
        long size = 0;
        var pending = new Stack<DirectoryInfo>([folder]);
        while (pending.TryPop(out var next))
        {
            try
            {
                foreach (var entry in next.EnumerateFileSystemInfos())
                {
                    if (IsLink(entry)) continue;
                    if (entry is DirectoryInfo directory) pending.Push(directory);
                    else if (entry is FileInfo file)
                    {
                        count++;
                        size += file.Length;
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Report what could be counted.
            }
        }
        return (count, size);
    }
}
