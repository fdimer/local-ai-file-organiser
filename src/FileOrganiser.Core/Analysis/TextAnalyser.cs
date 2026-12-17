using FileOrganiser.Core.Embedding;
using FileOrganiser.Core.Extraction;
using FileOrganiser.Core.Scanning;

namespace FileOrganiser.Core.Analysis;

/// <summary>
/// Reports the text inside a file, whether a PDF has a text layer at all and, when
/// given an embedder, the text's vector. Both come from one analyser so that each
/// file is opened and read once. Unlike the cheap analysers, this one opens the file.
/// </summary>
public sealed class TextAnalyser(
    TextEmbedder? embedder = null,
    int maxChars = TextExtraction.DefaultMaxChars) : IAnalyser
{
    public string Name => "text";

    public IEnumerable<Signal> Analyse(FileEntry file)
    {
        var result = TextExtraction.Extract(file, maxChars);

        yield return new PropertySignal("text-status", result.Status switch
        {
            TextStatus.Extracted => "extracted",
            TextStatus.NoText => "no text",
            TextStatus.Unsupported => "unsupported",
            _ => "failed",
        });

        if (result.Status == TextStatus.Extracted)
        {
            yield return new TextSignal("text", result.Text);
            if (embedder?.Embed(result.Text) is { } vector)
                yield return new VectorSignal("text-vector", vector);

            // Form shows in any part of a text, so a little of it is enough.
            if (FormReader.Clues(result.Text) is { } clues && embedder?.Embed(FormReader.SmallWords(result.Text), 2) is { } small)
            {
                yield return new VectorSignal("form-clues", clues);
                yield return new VectorSignal("small-words-vector", small);
            }
        }
        else if (result.Status == TextStatus.NoText && file.Extension == ".pdf")
        {
            yield return new PropertySignal("scanned", "yes");
        }
    }
}
