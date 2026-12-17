using System.Security.Cryptography;
using FileOrganiser.Core.Analysis;
using FileOrganiser.Core.Extraction;
using FileOrganiser.Core.Grouping;
using FileOrganiser.Core.Scanning;

namespace FileOrganiser.Core.Library;

/// <summary>What changed on disk since the index was last updated.</summary>
public sealed record UpdateReport(
    string? Refusal, int Unchanged, int Added, int Changed, int Moved, int Missing, IReadOnlyList<SkippedItem> Skipped,
    string? RootProject = null);

/// <summary>
/// Brings an index up to date with the folder. Only new and changed files are read.
/// The user's tree is never altered here: a moved or renamed file keeps its place, and a
/// file that cannot be found is remembered rather than forgotten.
/// </summary>
/// <param name="reader">Names the model and reader in use; a change causes everything to be read again.</param>
public sealed class IndexUpdater(IAnalyser analyser, string reader)
{
    private const int WordsKept = 300;

    /// <param name="progress">Called as (files read, files to check), and may save the index so far.</param>
    public UpdateReport Update(FileIndex index, Action<int, int>? progress = null)
    {
        var scan = Scanner.Scan(new ScanOptions(index.Root, index.Exceptions));
        if (!scan.Scanned)
            return new UpdateReport(scan.Refusal, 0, 0, 0, 0, 0, []);

        index.Suggestions = null;
        var readAll = index.Reader != reader;
        if (readAll)
        {
            // Forgotten at once, so that stopping halfway cannot leave two kinds of vector mixed.
            foreach (var file in index.Files.Where(f => !f.IsFolder))
                (file.Vector, file.FormClues, file.SmallWords, file.Status) = (null, null, null, "");
            index.Reader = reader;
        }

        var byPath = index.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var onDisk = scan.Files.Select(f => f.RelativePath)
            .Concat(scan.WholeFolders.Select(w => w.RelativePath))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Files whose path is gone. A new path may be one of these under another name.
        var gone = index.Files.Where(f => !f.IsFolder && !onDisk.Contains(f.Path) && LeftOut(f.Path, scan) is null).ToList();
        var seen = new HashSet<int>();
        int unchanged = 0, added = 0, changed = 0, moved = 0, done = 0;

        foreach (var found in scan.Files)
        {
            progress?.Invoke(++done, scan.Files.Count);
            if (byPath.TryGetValue(found.RelativePath, out var known) && !known.IsFolder)
            {
                seen.Add(known.Id);
                known.Presence = Presence.Here;
                var same = known.Size == found.Size && known.ModifiedUtc == found.ModifiedUtc;
                if (same && !NeedsReading(known))
                {
                    unchanged++;
                    continue;
                }
                Read(known, found);
                if (same) unchanged++;
                else changed++;
                continue;
            }

            var hash = HashOf(found);
            var old = Moved(found, hash, gone);
            if (old is not null)
            {
                gone.Remove(old);
                old.Path = found.RelativePath;
                old.Presence = Presence.Here;
                (old.Size, old.ModifiedUtc) = (found.Size, found.ModifiedUtc);
                if (NeedsReading(old)) Read(old, found);
                seen.Add(old.Id);
                moved++;
                continue;
            }

            var file = new IndexedFile { Id = index.NextFile++, Path = found.RelativePath };
            Read(file, found, hash);
            index.Files.Add(file);
            seen.Add(file.Id);
            added++;
        }

        foreach (var whole in scan.WholeFolders)
        {
            if (byPath.TryGetValue(whole.RelativePath, out var known) && known.IsFolder)
            {
                known.Presence = Presence.Here;
                seen.Add(known.Id);
                unchanged++;
                continue;
            }
            var folder = new IndexedFile
            {
                Id = index.NextFile++, Path = whole.RelativePath, IsFolder = true, Status = whole.Reason,
            };
            index.Files.Add(folder);
            seen.Add(folder.Id);
            added++;
        }

        foreach (var file in index.Files.Where(f => !seen.Contains(f.Id)))
            file.Presence = LeftOut(file.Path, scan)
                // A folder that is still there but no longer a project is simply not an item now.
                ?? (file.IsFolder && Directory.Exists(Path.Combine(index.Root, file.Path)) ? Presence.LeftOut : Presence.Missing);

        return new UpdateReport(null, unchanged, added, changed, moved,
            index.Files.Count(f => f.Presence == Presence.Missing), scan.Skipped, scan.RootProject);
    }

    /// <summary>
    /// The vanished file this one used to be, if that is certain. Readable files must have the
    /// same contents; others the same size and time of change. Two equal candidates mean no match.
    /// </summary>
    private static IndexedFile? Moved(FileEntry found, string? hash, List<IndexedFile> gone)
    {
        var matches = gone.Where(g => hash is not null
            ? g.Hash == hash
            : g.Hash is null && found.Size > 0 && g.Size == found.Size && g.ModifiedUtc == found.ModifiedUtc
              && string.Equals(Path.GetExtension(g.Path), found.Extension, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count > 1)
            matches = matches.Where(m => string.Equals(Path.GetFileName(m.Path), found.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    /// <summary>
    /// True when a file was never read, or could not even be opened: it may only have been in
    /// use by another program. One that was opened and found damaged stays damaged.
    /// </summary>
    private static bool NeedsReading(IndexedFile file) =>
        file.Status == "" || (file.Status == "failed" && file.Hash is null);

    private void Read(IndexedFile file, FileEntry found, string? hash = null)
    {
        hash ??= HashOf(found);
        var sameContents = hash is not null && hash == file.Hash && file.Status != "";
        (file.Size, file.ModifiedUtc, file.Hash) = (found.Size, found.ModifiedUtc, hash);
        if (sameContents) return;

        List<Signal> signals;
        try
        {
            signals = analyser.Analyse(found).ToList();
        }
        catch (Exception e) when (e is not (OutOfMemoryException or DllNotFoundException))
        {
            // One odd file must not stop the rest.
            signals = [];
        }
        file.Status = signals.OfType<PropertySignal>().FirstOrDefault(s => s.Name == "text-status")?.Value ?? "failed";
        file.Vector = signals.OfType<VectorSignal>().FirstOrDefault(s => s.Name == "text-vector")?.Values;
        file.FormClues = signals.OfType<VectorSignal>().FirstOrDefault(s => s.Name == "form-clues")?.Values;
        file.SmallWords = signals.OfType<VectorSignal>().FirstOrDefault(s => s.Name == "small-words-vector")?.Values;
        file.Words = signals.OfType<TextSignal>().FirstOrDefault(s => s.Name == "text") is { } text
            ? GroupNamer.WordsOf(text.Text, WordsKept)
            : [];
    }

    private static string? HashOf(FileEntry file)
    {
        if (!TextExtraction.Handles(file.Extension)) return null;
        try
        {
            using var stream = TextExtraction.OpenRead(file.FullPath);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Why a path was deliberately not listed by the scan, or null when it simply is not there.</summary>
    private static Presence? LeftOut(string path, ScanResult scan)
    {
        foreach (var item in scan.Skipped)
            if (PathText.SameOrInside(path, item.RelativePath))
                return item.Reason == Scanner.InCloud ? Presence.CloudOnly : Presence.LeftOut;

        // Not listed because of where it is, such as a picture in what has become a project.
        var project = scan.WholeFolders.FirstOrDefault(w => !PathText.Same(path, w.RelativePath) && PathText.SameOrInside(path, w.RelativePath));
        var unlisted = project is not null
            ? !WholeFolderRules.ListsInside(Path.GetRelativePath(project.RelativePath, path))
            : scan.RootProject is not null && !WholeFolderRules.ListsInside(path);
        return unlisted ? Presence.LeftOut : null;
    }
}
