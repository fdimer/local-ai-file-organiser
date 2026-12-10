using System.IO.Compression;
using System.Text;
using System.Xml;

namespace FileOrganiser.Core.Extraction;

/// <summary>
/// Word documents (.docx). A .docx file is a zip archive; the text is in
/// word/document.xml, in &lt;w:t&gt; elements grouped into &lt;w:p&gt; paragraphs.
/// </summary>
public sealed class WordExtractor : ITextExtractor
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public bool Handles(string extension) =>
        string.Equals(extension, ".docx", StringComparison.OrdinalIgnoreCase);

    public ExtractionResult Extract(string path, int maxChars)
    {
        try
        {
            using var stream = TextExtraction.OpenRead(path);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            var entry = zip.GetEntry("word/document.xml");
            if (entry is null)
                return ExtractionResult.Failed("not a Word document");

            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
            };

            var text = new StringBuilder();
            var inText = false;
            using var xml = XmlReader.Create(entry.Open(), settings);

            // Reading stops at the limit, so a huge or hostile archive is never unpacked in full.
            while (text.Length < maxChars && xml.Read())
            {
                switch (xml.NodeType)
                {
                    case XmlNodeType.Element when xml.NamespaceURI == W:
                        switch (xml.LocalName)
                        {
                            case "t": inText = !xml.IsEmptyElement; break;
                            case "tab": text.Append('\t'); break;
                            case "br" or "cr": text.Append('\n'); break;
                        }
                        break;

                    case XmlNodeType.EndElement when xml.NamespaceURI == W:
                        if (xml.LocalName == "t") inText = false;
                        else if (xml.LocalName == "p") text.Append('\n');
                        break;

                    case XmlNodeType.Text or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace when inText:
                        text.Append(xml.Value);
                        break;
                }
            }

            var truncated = text.Length >= maxChars;
            if (text.Length > maxChars)
                text.Length = maxChars;
            return ExtractionResult.From(text.ToString(), truncated, "the document has no text");
        }
        catch (Exception e) when (e is InvalidDataException or XmlException)
        {
            return ExtractionResult.Failed("damaged or not a Word document");
        }
    }
}
