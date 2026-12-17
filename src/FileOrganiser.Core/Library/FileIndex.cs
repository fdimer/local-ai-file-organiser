using System.Text.Json;
using System.Text.Json.Serialization;

namespace FileOrganiser.Core.Library;

/// <summary>Whether a file in the index could be found the last time its folder was scanned.</summary>
public enum Presence
{
    Here,

    /// <summary>Stored in the cloud only. What was learned from it earlier is still used.</summary>
    CloudOnly,

    /// <summary>Left out on purpose: excluded by the user, hidden, or now a program file in a project.</summary>
    LeftOut,

    /// <summary>Not found. Its place in the tree is remembered in case it comes back.</summary>
    Missing,
}

/// <summary>One file, or one project folder, as the index remembers it.</summary>
public sealed class IndexedFile
{
    public required int Id { get; init; }

    /// <summary>Relative to the root.</summary>
    public required string Path { get; set; }

    public bool IsFolder { get; init; }
    public long Size { get; set; }
    public DateTime ModifiedUtc { get; set; }

    /// <summary>SHA-256 of the contents, for files whose text can be read. Recognises a moved file.</summary>
    public string? Hash { get; set; }

    /// <summary>The outcome of reading the text: extracted, no text, unsupported or failed.</summary>
    public string Status { get; set; } = "";

    [JsonConverter(typeof(VectorConverter))]
    public float[]? Vector { get; set; }

    /// <summary>Measures of the text's form, for groups that collect a type of material.</summary>
    [JsonConverter(typeof(VectorConverter))]
    public float[]? FormClues { get; set; }

    /// <summary>The embedding of the text without the words that reveal its subject.</summary>
    [JsonConverter(typeof(VectorConverter))]
    public float[]? SmallWords { get; set; }

    /// <summary>The file's most frequent words, used only to suggest names for groups.</summary>
    public IReadOnlyList<string> Words { get; set; } = [];

    public Presence Presence { get; set; }

    /// <summary>The groups the user has confirmed this file in. It may be in several.</summary>
    public SortedSet<int> Groups { get; init; } = [];

    /// <summary>Groups the user has said this file does not belong in.</summary>
    public SortedSet<int> NotGroups { get; init; } = [];
}

/// <summary>What the files of a group have in common.</summary>
public enum Basis
{
    /// <summary>What they are about.</summary>
    Subject,

    /// <summary>What kind of document they are, such as leaflets or letters.</summary>
    Type,
}

/// <summary>A group the user has confirmed. Only the user changes it.</summary>
public sealed class ConfirmedGroup
{
    public required int Id { get; init; }
    public required string Name { get; set; }
    public int? Parent { get; set; }

    /// <summary>Told by the user. Guessing it from the files was tried, and was not reliable.</summary>
    public Basis Basis { get; set; }

    /// <summary>What the user last asked for the group to be divided by, or null.</summary>
    public string? DividedBy { get; set; }
}

/// <summary>Suggestions for dividing a confirmed group, waiting for the user's decisions.</summary>
/// <param name="Group">The group being divided.</param>
/// <param name="NewGroups">New groups suggested inside it.</param>
/// <param name="Fits">Files in it that fit a smaller group already there: file number, group number.</param>
public sealed record StoredDivision(int Group, List<StoredSuggestion> NewGroups, Dictionary<int, int> Fits);

/// <summary>A suggested group as it was first shown, so that it stays put while the user works.</summary>
/// <param name="Loose">File numbers in the group itself, not in groups inside it.</param>
public sealed record StoredSuggestion(string Number, string Name, List<int> Loose, List<StoredSuggestion> Children);

/// <summary>
/// Everything remembered about one root folder between runs: its files, and the tree the
/// user has confirmed. It holds file names and data derived from file contents, so it is
/// private: it stays on this computer and is never kept inside the organised folder, which
/// may itself be synchronised to a cloud service.
/// </summary>
public sealed class FileIndex
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public required string Root { get; init; }

    /// <summary>Which model and reader made the vectors. When it changes, all files are read again.</summary>
    public string Reader { get; set; } = "";

    public List<string> Exceptions { get; init; } = [];
    public List<IndexedFile> Files { get; init; } = [];
    public List<ConfirmedGroup> Groups { get; init; } = [];

    /// <summary>Suggested groups the user turned down, as lists of file numbers.</summary>
    public List<List<int>> RejectedSets { get; init; } = [];

    /// <summary>
    /// The new groups last worked out, or null when they must be worked out again. Working
    /// them out after every decision would rename and rearrange the ones still to be judged.
    /// </summary>
    public List<StoredSuggestion>? Suggestions { get; set; }

    /// <summary>At most one per group. Kept until decided, or until the group is divided again.</summary>
    public List<StoredDivision> Divisions { get; init; } = [];

    public int NextDivision { get; set; } = 1;

    public int NextFile { get; set; } = 1;
    public int NextGroup { get; set; } = 1;

    public IEnumerable<ConfirmedGroup> ChildrenOf(int? parent) =>
        Groups.Where(g => g.Parent == parent).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase);

    /// <summary>The group and every group beneath it.</summary>
    public HashSet<int> Within(int group)
    {
        var found = new HashSet<int> { group };
        var pending = new Queue<int>(found);
        while (pending.TryDequeue(out var next))
            foreach (var child in Groups.Where(g => g.Parent == next))
                if (found.Add(child.Id))
                    pending.Enqueue(child.Id);
        return found;
    }
}

/// <summary>Writes a vector as the base64 text of its bytes: a quarter of the size of written-out numbers.</summary>
internal sealed class VectorConverter : JsonConverter<float[]?>
{
    public override float[]? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        var bytes = reader.GetBytesFromBase64();
        var values = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, values, 0, values.Length * sizeof(float));
        return values;
    }

    public override void Write(Utf8JsonWriter writer, float[]? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }
        var bytes = new byte[value.Length * sizeof(float)];
        Buffer.BlockCopy(value, 0, bytes, 0, bytes.Length);
        writer.WriteBase64StringValue(bytes);
    }
}
