using System.Text;

namespace FileOrganiser.Core.Extraction;

/// <summary>Text files: plain text, Markdown and similar.</summary>
public sealed class PlainTextExtractor : ITextExtractor
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".rst", ".tex", ".csv", ".tsv", ".log",
    };

    public bool Handles(string extension) => Extensions.Contains(extension);

    public ExtractionResult Extract(string path, int maxChars)
    {
        // Four bytes is the most one character can take, so this always covers maxChars.
        var buffer = new byte[Math.Min(maxChars * 4L + 4, int.MaxValue / 2)];
        int read;
        bool more;
        using (var stream = TextExtraction.OpenRead(path))
        {
            read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            more = read == buffer.Length && stream.ReadByte() >= 0;
        }

        var text = Decode(buffer.AsSpan(0, read), more);
        if (text is null || text.Contains('\0'))
            return ExtractionResult.Failed("not readable text");

        var truncated = more || text.Length > maxChars;
        if (text.Length > maxChars)
            text = text[..maxChars];
        return ExtractionResult.From(text, truncated, "the file is empty");
    }

    /// <summary>
    /// Decodes by byte-order mark, then as UTF-8, then as Latin-1 for old Windows files.
    /// </summary>
    private static string? Decode(ReadOnlySpan<byte> bytes, bool cutShort)
    {
        if (bytes.StartsWith<byte>([0xFF, 0xFE]))
            return Encoding.Unicode.GetString(bytes[2..(bytes.Length - bytes.Length % 2)]);
        if (bytes.StartsWith<byte>([0xFE, 0xFF]))
            return Encoding.BigEndianUnicode.GetString(bytes[2..(bytes.Length - bytes.Length % 2)]);
        if (bytes.StartsWith<byte>([0xEF, 0xBB, 0xBF]))
            bytes = bytes[3..];

        try
        {
            // A decoder that is not flushed accepts a character cut in half at the end.
            var decoder = new UTF8Encoding(false, throwOnInvalidBytes: true).GetDecoder();
            var chars = new char[bytes.Length];
            var count = decoder.GetChars(bytes, chars, flush: !cutShort);
            return new string(chars, 0, count);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }
}
