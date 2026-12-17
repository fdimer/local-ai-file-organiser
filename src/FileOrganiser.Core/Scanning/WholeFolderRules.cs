namespace FileOrganiser.Core.Scanning;

/// <summary>
/// Recognises projects: folders whose files depend on each other, by cheap markers in the
/// folder itself. A project is shown as one item. Documents inside it are listed as well,
/// but not its program files, nor anything in folders of downloaded or generated material.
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

    /// <summary>Documents a person may have written. Tables and logs are left out: in a project they are usually data.</summary>
    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".docx", ".txt", ".md", ".markdown", ".rst", ".tex",
    };

    /// <summary>Text files that are read by tools, not people.</summary>
    private static readonly HashSet<string> ToolFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "CMakeLists.txt", "requirements.txt", "robots.txt", "top_level.txt", "SOURCES.txt",
    };

    private static readonly HashSet<string> GeneratedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "bower_components", "packages", "vendor", "site-packages", "venv", "env", "__pycache__",
        "bin", "obj", "build", "dist", "out", "target", "Debug", "Release", "Pods", "DerivedData",
    };

    /// <summary>True for folders inside a project that hold downloaded or generated material, or a tool's own files.</summary>
    public static bool IsGenerated(string folderName) =>
        folderName.StartsWith('.') || GeneratedFolders.Contains(folderName);

    /// <summary>True when a file inside a project is listed on its own, given its path from the project's folder.</summary>
    public static bool ListsInside(string path)
    {
        var name = Path.GetFileName(path);
        var folders = (Path.GetDirectoryName(path) ?? "").Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        return DocumentExtensions.Contains(Path.GetExtension(name)) && !ToolFiles.Contains(name) && !folders.Any(IsGenerated);
    }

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
