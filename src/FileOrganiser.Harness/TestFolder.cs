using System.IO.Compression;
using System.Security;
using System.Text;
using PdfEditor.Core;

namespace FileOrganiser.Harness;

/// <summary>
/// Builds a synthetic folder to develop against, so an unfinished build is never
/// pointed at real files. The content is made up and is the same on every run.
/// </summary>
public static class TestFolder
{
    /// <summary>Number of files the scanner should list for a freshly made folder.</summary>
    public const int ExpectedFiles = 39;

    /// <summary>Number of projects.</summary>
    public const int ExpectedWholeFolders = 3;

    /// <summary>Number of hidden items the scanner should leave out.</summary>
    public const int ExpectedHidden = 1;

    private static readonly (string Topic, string[] Sentences)[] Topics =
    [
        ("tax",
        [
            "Tax invoice for services rendered during the month.",
            "Total amount payable includes goods and services tax of ten per cent.",
            "Payment is due within fourteen days by bank transfer.",
            "This receipt may be kept as a record for the income tax return.",
            "Deductible work expenses are itemised on the attached statement.",
        ]),
        ("recipe",
        [
            "Preheat the oven and grease a large baking dish.",
            "Chop the onions and garlic, then fry gently in olive oil.",
            "Add the flour, butter and two eggs and mix into a dough.",
            "Simmer the sauce for twenty minutes and season with salt and pepper.",
            "Serve warm with fresh bread and a green salad.",
        ]),
        ("music",
        [
            "The melody opens in the key of G major over a walking bass line.",
            "Practise the chord changes slowly with a metronome.",
            "The second verse repeats the harmony with a syncopated rhythm.",
            "Guitar tablature and chord diagrams are given above the staff.",
            "The composer resolves the dominant seventh to the tonic.",
        ]),
        ("physics",
        [
            "The wave function evolves according to the Schrodinger equation.",
            "Conservation of momentum fixes the velocities after the collision.",
            "The electric field is the negative gradient of the potential.",
            "Entropy increases in an isolated thermodynamic system.",
            "The Lagrangian is the kinetic energy minus the potential energy.",
        ]),
        ("travel",
        [
            "The flight departs in the morning and arrives late in the evening.",
            "Hotel booking confirmed for three nights with breakfast included.",
            "Remember passports, travel insurance and the rental car voucher.",
            "The walking trail to the lookout takes about two hours.",
            "Train tickets for the coastal route are collected at the station.",
        ]),
    ];

    /// <summary>Creates the folder. Refuses if it already exists, so nothing is ever overwritten.</summary>
    public static void Create(string path)
    {
        var root = Path.GetFullPath(path);
        if (Directory.Exists(root) || File.Exists(root))
            throw new IOException($"'{root}' already exists. Choose a new folder name.");
        Directory.CreateDirectory(root);

        var n = 0;
        void Text(string relative, string topic) => Write(root, relative, Body(topic, n++), n);
        void Stub(string relative) => Write(root, relative, "placeholder\n", n++);
        void Pdf(string relative, string? topic) =>
            Make(root, relative, n, path => WritePdf(path, topic is null ? "" : Body(topic, n++)));
        void Docx(string relative, string topic) =>
            Make(root, relative, n, path => WriteDocx(path, Body(topic, n++)));

        // Loose in the root, as files pile up in a downloads folder.
        Text("invoice-2024-03.txt", "tax");
        Text("invoice-2024-04.txt", "tax");
        Text("Receipt hardware store 2025.txt", "tax");
        Text("lasagne.txt", "recipe");
        Text("AnzacBiscuits.md", "recipe");
        Text("blues in G.txt", "music");
        Text("quantum notes.md", "physics");
        Text("itinerary Tasmania 2025.txt", "travel");
        Pdf("scan0001.pdf", null);          // pages but no text, like a scan
        Pdf("Tax summary 2024.pdf", "tax");
        Docx("Letter about travel insurance.docx", "travel");
        Stub("broken.pdf");                  // not a real PDF
        Make(root, "old notes latin1.txt", n++, path =>
            File.WriteAllBytes(path, Encoding.Latin1.GetBytes("Café menu and crème brûlée recipe.\n")));
        Stub("IMG_2041.jpg");
        Stub("IMG_2042.jpg");
        Stub("budget.xlsx");
        Stub("no extension");

        // Already grouped by hand: free labels.
        Text(@"Music\chord chart - autumn.txt", "music");
        Text(@"Music\practice plan.txt", "music");
        Text(@"Music\harmony book notes.md", "music");
        Stub(@"Music\demo take 3.mp3");
        Text(@"Recipes\pumpkin soup.txt", "recipe");
        Text(@"Recipes\sourdough.txt", "recipe");
        Docx(@"Recipes\christmas menu.docx", "recipe");

        // A folder that mixes topics, and nesting several levels deep.
        Text(@"Old stuff\tax return 2022.txt", "tax");
        Text(@"Old stuff\mechanics homework.txt", "physics");
        Text(@"Old stuff\misc\hotel booking.txt", "travel");
        Text(@"Old stuff\misc\deeper\thermodynamics summary.md", "physics");
        Text(@"Old stuff\misc\deeper\still deeper\pancakes.txt", "recipe");
        Text(@"Uni\Physics\electromagnetism.txt", "physics");
        Text(@"Uni\Physics\lagrangian mechanics.txt", "physics");
        Pdf(@"Uni\Physics\optics lecture.pdf", "physics");
        Text(@"Trips\2023 Japan\rail pass.txt", "travel");
        Text(@"Trips\2023 Japan\packing list.txt", "travel");
        Stub(@"Trips\2023 Japan\P1000311.jpg");
        Text(@"Work\Invoices\invoice-2025-01.txt", "tax");
        Text(@"Work\Invoices\invoice-2025-02.txt", "tax");
        Directory.CreateDirectory(Path.Combine(root, "Empty folder"));

        // Projects. Of these files, only README.md and the design notes are documents.
        Stub(@"my-website\index.html");
        Stub(@"my-website\style.css");
        Stub(@"my-website\img\logo.png");
        Stub(@"tool-repo\.git\HEAD");
        Stub(@"tool-repo\README.md");
        Stub(@"tool-repo\src\main.py");
        Stub(@"CodeProject\App.csproj");
        Stub(@"CodeProject\Program.cs");

        Docx(@"CodeProject\docs\design notes.docx", "physics");
        Stub(@"CodeProject\requirements.txt");
        Stub(@"CodeProject\node_modules\library\README.md");
        Stub(@"CodeProject\bin\Release\notice.txt");

        // A hidden file, which the scanner must leave out.
        Stub("hidden-settings.ini");
        File.SetAttributes(Path.Combine(root, "hidden-settings.ini"), FileAttributes.Hidden);
    }

    /// <summary>Creates a new flat folder from given texts, in the format each file name calls for.</summary>
    public static void CreateFrom(string path, IEnumerable<(string Name, string Text)> documents)
    {
        var root = Path.GetFullPath(path);
        if (Directory.Exists(root) || File.Exists(root))
            throw new IOException($"'{root}' already exists. Choose a new folder name.");
        Directory.CreateDirectory(root);

        foreach (var (name, text) in documents)
        {
            var target = Path.Combine(root, name);
            var lines = Wrap(text, 80);
            switch (Path.GetExtension(name))
            {
                case ".pdf": WritePdf(target, lines); break;
                case ".docx": WriteDocx(target, text); break;
                default: File.WriteAllText(target, text); break;
            }
        }
    }

    private static string Wrap(string text, int width)
    {
        var wrapped = new StringBuilder();
        var column = 0;
        foreach (var word in text.Split(' '))
        {
            if (column > 0 && column + word.Length >= width) { wrapped.Append('\n'); column = 0; }
            else if (column > 0) { wrapped.Append(' '); column++; }
            wrapped.Append(word);
            column += word.Length;
        }
        return wrapped.ToString();
    }

    private static string Body(string topic, int seed)
    {
        var sentences = Topics.First(t => t.Topic == topic).Sentences;
        var text = new StringBuilder();
        for (var i = 0; i < 4; i++)
            text.AppendLine(sentences[(seed + i * 2) % sentences.Length]);
        return text.ToString();
    }

    private static void Write(string root, string relative, string content, int index) =>
        Make(root, relative, index, path => File.WriteAllText(path, content));

    private static void Make(string root, string relative, int index, Action<string> write)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        write(path);

        // Spread the dates over a few years so date signals have something to show.
        var stamp = new DateTime(2022, 1, 15, 9, 0, 0, DateTimeKind.Utc).AddDays(index * 37);
        File.SetCreationTimeUtc(path, stamp);
        File.SetLastWriteTimeUtc(path, stamp.AddHours(index));
    }

    /// <summary>A one-page PDF with the text as real text. Empty text gives a page with no text layer.</summary>
    private static void WritePdf(string path, string text)
    {
        using var document = PdfDocument.Create();
        document.AddPage();
        var y = 72.0;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            document.AddText(0, 72, y, line);
            y += 20;
        }
        document.Save(path);
    }

    /// <summary>A minimal but valid Word document, one paragraph per line of text.</summary>
    private static void WriteDocx(string path, string text)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        void Part(string name, string xml)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + xml);
        }

        Part("[Content_Types].xml",
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
            "</Types>");
        Part("_rels/.rels",
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
            "</Relationships>");

        var paragraphs = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => $"<w:p><w:r><w:t xml:space=\"preserve\">{SecurityElement.Escape(line)}</w:t></w:r></w:p>");
        Part("word/document.xml",
            "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" +
            string.Concat(paragraphs) + "</w:body></w:document>");
    }
}
