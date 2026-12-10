using System.Text;

namespace FileOrganiser.Harness;

/// <summary>
/// Builds a synthetic folder to develop against, so an unfinished build is never
/// pointed at real files. The content is made up and is the same on every run.
/// </summary>
public static class TestFolder
{
    /// <summary>Number of files the scanner should list for a freshly made folder.</summary>
    public const int ExpectedFiles = 31;

    /// <summary>Number of folders that must stay whole.</summary>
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

        // Loose in the root, as files pile up in a downloads folder.
        Text("invoice-2024-03.txt", "tax");
        Text("invoice-2024-04.txt", "tax");
        Text("Receipt hardware store 2025.txt", "tax");
        Text("lasagne.txt", "recipe");
        Text("AnzacBiscuits.md", "recipe");
        Text("blues in G.txt", "music");
        Text("quantum notes.md", "physics");
        Text("itinerary Tasmania 2025.txt", "travel");
        Stub("scan0001.pdf");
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

        // A folder that mixes topics, and nesting several levels deep.
        Text(@"Old stuff\tax return 2022.txt", "tax");
        Text(@"Old stuff\mechanics homework.txt", "physics");
        Text(@"Old stuff\misc\hotel booking.txt", "travel");
        Text(@"Old stuff\misc\deeper\thermodynamics summary.md", "physics");
        Text(@"Old stuff\misc\deeper\still deeper\pancakes.txt", "recipe");
        Text(@"Uni\Physics\electromagnetism.txt", "physics");
        Text(@"Uni\Physics\lagrangian mechanics.txt", "physics");
        Text(@"Trips\2023 Japan\rail pass.txt", "travel");
        Text(@"Trips\2023 Japan\packing list.txt", "travel");
        Stub(@"Trips\2023 Japan\P1000311.jpg");
        Text(@"Work\Invoices\invoice-2025-01.txt", "tax");
        Text(@"Work\Invoices\invoice-2025-02.txt", "tax");
        Directory.CreateDirectory(Path.Combine(root, "Empty folder"));

        // Folders that must stay whole.
        Stub(@"my-website\index.html");
        Stub(@"my-website\style.css");
        Stub(@"my-website\img\logo.png");
        Stub(@"tool-repo\.git\HEAD");
        Stub(@"tool-repo\README.md");
        Stub(@"tool-repo\src\main.py");
        Stub(@"CodeProject\App.csproj");
        Stub(@"CodeProject\Program.cs");

        // A hidden file, which the scanner must leave out.
        Stub("hidden-settings.ini");
        File.SetAttributes(Path.Combine(root, "hidden-settings.ini"), FileAttributes.Hidden);
    }

    private static string Body(string topic, int seed)
    {
        var sentences = Topics.First(t => t.Topic == topic).Sentences;
        var text = new StringBuilder();
        for (var i = 0; i < 4; i++)
            text.AppendLine(sentences[(seed + i * 2) % sentences.Length]);
        return text.ToString();
    }

    private static void Write(string root, string relative, string content, int index)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);

        // Spread the dates over a few years so date signals have something to show.
        var stamp = new DateTime(2022, 1, 15, 9, 0, 0, DateTimeKind.Utc).AddDays(index * 37);
        File.SetCreationTimeUtc(path, stamp);
        File.SetLastWriteTimeUtc(path, stamp.AddHours(index));
    }
}
