namespace FileOrganiser.Core.Scanning;

/// <summary>
/// Decides whether a folder may be used as the root to organise.
/// Refuses drive roots, system and application folders, and any folder that contains them.
/// </summary>
public static class RootGuard
{
    /// <summary>Returns null when the root is acceptable, otherwise the reason it is refused.</summary>
    public static string? Check(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
            return "No folder was given.";

        string full;
        try { full = PathText.Normalise(root); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "The folder path is not valid.";
        }

        if (!Directory.Exists(full))
            return "The folder does not exist.";

        if (PathText.Same(full, PathText.Normalise(Path.GetPathRoot(full) ?? full)))
            return "A whole drive cannot be organised. Choose a folder inside it.";

        if ((new DirectoryInfo(full).Attributes & FileAttributes.ReparsePoint) != 0)
            return "The folder is a link to another location. Choose the real folder.";

        foreach (var (path, label) in ProtectedFolders())
        {
            if (PathText.SameOrInside(full, path))
                return $"The folder is inside {label}, which is off limits.";
            if (PathText.SameOrInside(path, full))
                return $"The folder contains {label}, which is off limits. Choose a folder further in.";
        }

        return null;
    }

    private static IEnumerable<(string Path, string Label)> ProtectedFolders()
    {
        (Environment.SpecialFolder Folder, string Label)[] known =
        [
            (Environment.SpecialFolder.Windows, "the Windows folder"),
            (Environment.SpecialFolder.ProgramFiles, "Program Files"),
            (Environment.SpecialFolder.ProgramFilesX86, "Program Files"),
            (Environment.SpecialFolder.CommonApplicationData, "the shared application data folder"),
            (Environment.SpecialFolder.ApplicationData, "your application data folder"),
            (Environment.SpecialFolder.LocalApplicationData, "your application data folder"),
        ];

        foreach (var (folder, label) in known)
        {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrEmpty(path))
                yield return (PathText.Normalise(path), label);
        }
    }
}

/// <summary>Path comparisons that ignore case and trailing separators, as Windows does.</summary>
public static class PathText
{
    public static string Normalise(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    public static bool Same(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="path"/> is <paramref name="parent"/> or lies beneath it.</summary>
    public static bool SameOrInside(string path, string parent)
    {
        if (Same(path, parent)) return true;
        var prefix = parent.EndsWith(Path.DirectorySeparatorChar) ? parent : parent + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
