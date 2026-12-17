using System.Text;

namespace FileOrganiser.Core.Extraction;

/// <summary>Removes what is not valid Unicode, which later steps refuse to process.</summary>
public static class TextCleaner
{
    /// <summary>PDFium puts this in place of the hyphen where a word is divided across two lines.</summary>
    private const char DividedWord = '\uFFFE';

    /// <summary>
    /// Rejoins words divided across lines, and replaces half characters (one of a pair of
    /// surrogates without the other, as damaged fonts and cut-off text produce) with a space.
    /// </summary>
    public static string Clean(string text)
    {
        if (!NeedsCleaning(text)) return text;

        var clean = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == DividedWord)
            {
                while (i + 1 < text.Length && char.IsWhiteSpace(text[i + 1])) i++;
            }
            else if (!char.IsSurrogate(c))
            {
                clean.Append(c);
            }
            else if (i + 1 < text.Length && char.IsSurrogatePair(c, text[i + 1]))
            {
                clean.Append(c).Append(text[++i]);
            }
            else
            {
                clean.Append(' ');
            }
        }
        return clean.ToString();
    }

    private static bool NeedsCleaning(string text)
    {
        foreach (var c in text)
            if (c == DividedWord || char.IsSurrogate(c))
                return true;
        return false;
    }
}
