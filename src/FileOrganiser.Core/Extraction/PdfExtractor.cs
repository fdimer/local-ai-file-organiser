using System.Text;
using PdfEditor.Core;

namespace FileOrganiser.Core.Extraction;

/// <summary>
/// PDF files, read with PdfEngine. A PDF with pages but no text is reported as
/// NoText: it is almost always a scan, which is itself a useful signal.
/// </summary>
public sealed class PdfExtractor : ITextExtractor
{
    /// <summary>PdfEngine loads the whole file into memory, so very large files are left alone.</summary>
    private const long MaxFileBytes = 256L * 1024 * 1024;

    // PDFium is not thread-safe, even across separate documents.
    private static readonly Lock Pdfium = new();

    public bool Handles(string extension) =>
        string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase);

    public ExtractionResult Extract(string path, int maxChars)
    {
        byte[] data;
        using (var stream = TextExtraction.OpenRead(path))
        {
            if (stream.Length > MaxFileBytes)
                return ExtractionResult.Failed("too large to read");
            data = new byte[stream.Length];
            stream.ReadExactly(data);
        }

        lock (Pdfium)
        {
            try
            {
                using var document = PdfDocument.Open(data);
                var text = new StringBuilder();
                var pages = document.PageCount;
                var page = 0;
                for (; page < pages && text.Length < maxChars; page++)
                    text.Append(document.GetPageText(page)).Append('\n');

                var truncated = page < pages || text.Length > maxChars;
                if (text.Length > maxChars)
                    text.Length = maxChars;
                return ExtractionResult.From(text.ToString(), truncated, "no text layer, probably a scan");
            }
            catch (Exception e) when (e is not (DllNotFoundException or OutOfMemoryException))
            {
                return ExtractionResult.Failed("damaged or password-protected");
            }
        }
    }
}
