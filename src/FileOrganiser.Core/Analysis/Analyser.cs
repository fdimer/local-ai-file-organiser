using FileOrganiser.Core.Scanning;

namespace FileOrganiser.Core.Analysis;

/// <summary>
/// One piece of evidence about a file. Grouping and prediction work on signals only
/// and know nothing about file types, which is what lets new analysers be added later.
/// </summary>
public abstract record Signal(string Name);

/// <summary>A named fact with a small set of possible values, such as kind = document.</summary>
public sealed record PropertySignal(string Name, string Value) : Signal(Name);

/// <summary>Readable text taken from the file or its name.</summary>
public sealed record TextSignal(string Name, string Text) : Signal(Name);

/// <summary>A point in a vector space, such as a text embedding.</summary>
public sealed record VectorSignal(string Name, float[] Values) : Signal(Name);

/// <summary>
/// A source of evidence about files. Every analyser, general or specialised,
/// goes through this one interface.
/// </summary>
public interface IAnalyser
{
    string Name { get; }

    /// <summary>Returns what this analyser can tell about the file. May be nothing.</summary>
    IEnumerable<Signal> Analyse(FileEntry file);
}
