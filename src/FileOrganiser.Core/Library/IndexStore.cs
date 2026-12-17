using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FileOrganiser.Core.Scanning;

namespace FileOrganiser.Core.Library;

/// <summary>Loads and saves the index of a root folder.</summary>
/// <param name="folder">Where indexes are kept. Must not be inside the folder being organised.</param>
public sealed class IndexStore(string? folder = null)
{
    private readonly string _folder = folder is null ? DefaultFolder : Path.GetFullPath(folder);

    /// <summary>The user's local application data, which Windows does not copy to other computers.</summary>
    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalAiFileOrganiser");

    /// <summary>The index file for a root. Its name does not reveal the folder it belongs to.</summary>
    /// <exception cref="InvalidOperationException">The index would be inside the folder being organised.</exception>
    public string PathFor(string root)
    {
        if (PathText.SameOrInside(_folder, PathText.Normalise(root)))
            throw new InvalidOperationException("The index must not be kept inside the folder being organised.");

        var key = Encoding.UTF8.GetBytes(PathText.Normalise(root).ToUpperInvariant());
        return Path.Combine(_folder, Convert.ToHexString(SHA256.HashData(key))[..16].ToLowerInvariant() + ".json");
    }

    /// <summary>The stored index, or null when there is none yet.</summary>
    /// <exception cref="InvalidDataException">The file is damaged or from a newer version.</exception>
    public FileIndex? Load(string root)
    {
        var path = PathFor(root);
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = File.OpenRead(path);
            var index = JsonSerializer.Deserialize<FileIndex>(stream)
                        ?? throw new InvalidDataException($"The index is empty: {path}");
            return index.Version <= FileIndex.CurrentVersion
                ? index
                : throw new InvalidDataException("The index was made by a newer version of this program.");
        }
        catch (JsonException e)
        {
            // Never replaced silently: it may hold the user's only record of their tree.
            throw new InvalidDataException(
                $"The index is damaged: {path}. The copy before the last change is beside it, ending in .bak.", e);
        }
    }

    /// <summary>Writes a new file first and then swaps it in, so a crash cannot lose the index.</summary>
    public void Save(FileIndex index)
    {
        var path = PathFor(index.Root);
        Directory.CreateDirectory(_folder);
        var fresh = path + ".new";
        using (var stream = File.Create(fresh))
        {
            JsonSerializer.Serialize(stream, index);
            stream.Flush(flushToDisk: true);
        }
        if (File.Exists(path)) File.Replace(fresh, path, path + ".bak");
        else File.Move(fresh, path);
    }
}
