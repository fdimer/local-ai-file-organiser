namespace FileOrganiser.Core.Scanning;

/// <summary>
/// Recognises folders that must stay whole, by cheap markers in the folder itself.
/// No file content is read.
/// </summary>
public static class WholeFolderRules
{
    private static readonly Dictionary<string, string> MarkerFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        [".git"] = "git repository",
        [".hg"] = "Mercurial repository",
        [".svn"] = "Subversion working copy",
        [".vs"] = "Visual Studio project",
        [".idea"] = "code project",
        [".vscode"] = "code project",
        ["node_modules"] = "Node.js project",
    };

    private static readonly Dictionary<string, string> MarkerFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["package.json"] = "Node.js project",
        ["Cargo.toml"] = "Rust project",
        ["pyproject.toml"] = "Python project",
        ["setup.py"] = "Python project",
        ["go.mod"] = "Go project",
        ["pom.xml"] = "Java project",
        ["build.gradle"] = "Java project",
        ["CMakeLists.txt"] = "C or C++ project",
        ["Makefile"] = "code project",
        ["index.html"] = "website",
        ["index.htm"] = "website",
    };

    private static readonly Dictionary<string, string> MarkerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".sln"] = ".NET solution",
        [".slnx"] = ".NET solution",
        [".csproj"] = ".NET project",
        [".fsproj"] = ".NET project",
        [".vbproj"] = ".NET project",
        [".vcxproj"] = "C++ project",
        [".xcodeproj"] = "Xcode project",
    };

    /// <summary>Returns why the folder must stay whole, or null when it may be dismantled.</summary>
    public static string? Detect(string folder)
    {
        IEnumerable<string> entries;
        try { entries = Directory.EnumerateFileSystemEntries(folder); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return null;
        }

        string? found = null;
        try
        {
            foreach (var entry in entries)
            {
                var name = Path.GetFileName(entry);
                if (MarkerFolders.TryGetValue(name, out var reason) && Directory.Exists(entry))
                    return reason;
                if (MarkerFiles.TryGetValue(name, out reason) ||
                    MarkerExtensions.TryGetValue(Path.GetExtension(name), out reason))
                    found ??= reason;
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            // Keep whatever was found before the folder became unreadable.
        }

        return found;
    }
}
