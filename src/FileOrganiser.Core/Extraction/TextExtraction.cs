using FileOrganiser.Core.Scanning;

namespace FileOrganiser.Core.Extraction;

public enum TextStatus
{
    /// <summary>Readable text was found.</summary>
    Extracted,

    /// <summary>The file was read but holds no text, such as a scanned PDF.</summary>
    NoText,

    /// <summary>No extractor handles this kind of file yet.</summary>
    Unsupported,

    /// <summary>The file could not be read: damaged, locked, protected or too large.</summary>
    Failed,
}

/// <summary>The outcome of trying to read the text of one file.</summary>
/// <param name="Truncated">True when the file held more text than the limit and only the start was kept.</param>
public sealed record ExtractionResult(TextStatus Status, string Text, string Detail, bool Truncated = false)
{
    public static ExtractionResult Unsupported { get; } = new(TextStatus.Unsupported, "", "no extractor for this kind of file");

    public static ExtractionResult Failed(string why) => new(TextStatus.Failed, "", why);

    /// <summary>Extracted if there is anything but white space, otherwise NoText.</summary>
    public static ExtractionResult From(string text, bool truncated, string emptyDetail)
    {
        var trimmed = TextCleaner.Clean(text).Trim();
        return trimmed.Length > 0
            ? new ExtractionResult(TextStatus.Extracted, trimmed, "", truncated)
            : new ExtractionResult(TextStatus.NoText, "", emptyDetail);
    }
}

/// <summary>Reads the text of one kind of file. Extractors open files for reading only.</summary>
public interface ITextExtractor
{
    bool Handles(string extension);

    /// <param name="maxChars">Stop after roughly this many characters.</param>
    ExtractionResult Extract(string path, int maxChars);
}

/// <summary>
/// Stage 2 of the pipeline: readable text from a file, whatever its format.
/// Files are opened read-only and shared, so nothing is changed or locked.
/// </summary>
public static class TextExtraction
{
    /// <summary>
    /// How much text is kept per file. The start of a document is enough to tell
    /// what it is about, and a limit keeps very large files quick and safe to read.
    /// </summary>
    public const int DefaultMaxChars = 100_000;

    private static readonly ITextExtractor[] Extractors =
        [new PlainTextExtractor(), new WordExtractor(), new PdfExtractor()];

    public static bool Handles(string extension) => Extractors.Any(e => e.Handles(extension));

    public static ExtractionResult Extract(FileEntry file, int maxChars = DefaultMaxChars)
    {
        var extractor = Extractors.FirstOrDefault(e => e.Handles(file.Extension));
        if (extractor is null)
            return ExtractionResult.Unsupported;

        try
        {
            return extractor.Extract(file.FullPath, maxChars);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ExtractionResult.Failed("could not be opened");
        }
    }

    internal static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}
