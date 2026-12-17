# Handover: local AI file organiser

Written 10 December 2026 for the Claude Code session that will build this project. It records what was discussed and agreed in the planning chat, what is still undecided, and how the owner wants the work done.

## Status

- **The build started on 10 December 2026**, after the decisions below were settled with the owner.
- **Built so far: stage 1 (scan), stage 2 (extract text), stage 3 (embed), the first half of stage 4 (group and name) and the analyser interface.** Nothing moves files yet.
  - The scanner lists the files under a root, shows each project as one item and lists the documents in it, honours the user's exceptions, refuses system folders and drive roots, and leaves out links (but not files that OneDrive has marked while synchronising, which look alike), hidden items and cloud-only files.
  - Text is read from plain text and Markdown, Word (.docx) and PDF, up to 100,000 characters per file. A PDF with no text is reported as a probable scan. Damaged or protected files are reported and skipped.
  - The cheap analysers report extension, kind, name words, a year in the name, and the existing folder. The text analyser reports the text and the "scanned" property.
  - Text is embedded with bge-small-en-v1.5 into a vector of 384 numbers, on the CPU. The model reads 512 tokens at once, so longer text is split into pieces and the vectors averaged; at most 8 pieces per file, spread evenly from start to end.
  - Documents are grouped by meaning and each group is given a suggested name. Method: a Ward tree over the vectors, cut at the number of groups with the best mean silhouette; a group holding more than half the files is then divided once more if its halves are clearly distinct. Files nearer to another group, and groups under 3 files, get no suggestion.
  - Names are the two words, among a group's most distinctive, that the model places closest to the group's meaning. They are rough and expected to be edited.
- **Not yet read:** OCR for scans, Excel, PowerPoint, old .doc, RTF and OpenDocument files.
- **Measured on 16 December 2026** (`measure development` and `measure heldback`), against sorting by file extension. Precision: of the pairs put together, the share that belong together. Recall: of the pairs that belong together, the share put together.

  | Collection | Precision | Recall | F1 | F1 by extension |
  | --- | --- | --- | --- | --- |
  | Development, many topics | 0.89 | 0.92 | 0.90 | 0.18 |
  | Development, one dominant | 1.00 | 0.93 | 0.96 | 0.36 |
  | Development, one topic only | 1.00 | 0.90 | 0.95 | 0.48 |
  | Held back, many topics | 0.92 | 0.56 | 0.69 | 0.21 |
  | Held back, one dominant | 1.00 | 0.76 | 0.86 | 0.29 |
  | Held back, one topic only | 1.00 | 0.60 | 0.75 | 0.40 |

  The held-back set was scored once, after the method was fixed. Its weakness is dividing too finely (pets and software each became two groups). It has now been seen, so a change made to improve that needs a new held-back set to prove it. All documents are short, synthetic and written by Claude; real files are still untested.
- **Stability, and two changes tried and rejected (17 December 2026).** On the owner's test folder, adding two files dissolved an unrelated group. `measure` now also reports how many groups survive adding two files, and there is a second held-back set (`heldback2`). F1 for the three collections in each set (many topics, one dominant, one topic only):

  | Method | Development | Held back | Held back 2 |
  | --- | --- | --- | --- |
  | Current | 0.90, 0.96, 0.95 | 0.69, 0.86, 0.75 | 0.66, 0.68, 0.00 |
  | Repeated agreement | 0.93, 1.00, 1.00 | 0.74, 0.74, 0.53 | 0.66, 0.72, 0.00 |
  | Current, plus a check on loose groups | 0.90, 0.96, 0.95 | 0.67, 0.86, 0.53 | 0.66, 0.68, 0.00 |

  - Repeated agreement (group 40 times without a random fifth of the files, keep what stays together) fixed the owner's case and won on the development set, but not on unseen documents. It was also less stable on the first held-back set. Neither change was kept; the grouping code is unchanged.
  - The sets are small, so differences of a few hundredths mean little. All three have now been seen.
  - The common failure is choosing a single level of detail: groups come out too fine in one place and too coarse in another (wild and caged birds were never separated). Tuning that choice has not generalised.
- **Grouping with several levels is built (17 December 2026):** `GroupTree`, used by `suggest`. It keeps a branch of the clustering tree as a group when it belongs to the best flat division, when its files are clearly nearer to each other than to the neighbouring branch, or, above the flat groups, when its two halves are clearly related. Files can sit directly in a group that also has smaller groups inside. The flat `Grouper` remains, both as a step in this and for comparison.
  - `measure` scores trees by *found* (how closely the best matching group agrees with each true topic, 1 is perfect) and *real* (the share of groups that match some true topic). On the third held-back set, scored once:

    | Held back 3 | Flat: found, real | Several levels: found, real |
    | --- | --- | --- |
    | Many topics | 0.60, 0.63 | 0.62, 0.67 |
    | One dominant | 0.66, 1.00 | 0.62, 0.67 |
    | One topic only | 0.86, 1.00 | 0.86, 1.00 |

  - So on unseen synthetic documents it is level with the flat method, not better. It was kept because the virtual tree needs levels, and because it gave sensible results on the owner's medical files.
  - After that score, a self-test showed unrelated topics being joined under umbrella groups; the rule for related halves was added to stop it. Found on this set did not change; real became 0.70, 0.67 and 1.00. That rule has not been tested on unseen documents.
  - The synthetic documents are one to three sentences long, so their vectors are weak evidence. Further tuning on them is unlikely to help. Better evidence: longer documents, and the user's own corrections.
  - **Vague groups at the top (17 December 2026).** On a mixed folder of the owner's, medical files, maths books and letters were put under one top group, because the best flat division was roughly "financial" and "everything else". Broad groups are now shown only when their halves are clearly related. Chosen on 84 collections mixed from the first four sets; checked once on 81 from a new set, `heldback4`:

    | heldback4 | Found | Real | Files under a top group of mixed topics |
    | --- | --- | --- | --- |
    | Before | 0.795 | 0.794 | 20% |
    | After | 0.782 | 0.805 | 8% |

    The cost: a broad topic whose parts differ a good deal is more often shown as its parts side by side, without a heading above them (music scores and books about music, for example). The owner asked for that where a topic dominates; elsewhere the user can make the heading.

    Taking a finer flat division instead was also tried, and made the groups worse.
  - Known gaps: whether two extra files disturb the tree is not measured, and confirmed groups are not yet kept fixed (that needs the stored index).
- **The stored index, the confirmed tree and the learning are built (17 December 2026)**, in `Library`. Files on disk are still only read.
  - **Index:** one JSON file per root folder, in `%LOCALAPPDATA%\LocalAiFileOrganiser`. It holds file names, vectors, up to 300 frequent words per file (for naming groups) and the user's tree, but not the text. It is never kept inside the organised folder, which may be synchronised to a cloud service. It is not encrypted. Saving swaps in a new file and keeps the previous one as `.bak`; a damaged index is reported, never replaced.
  - **Updating** reads only new and changed files. A moved or renamed file is recognised by its contents (files without a text reader: by size and time of change) and keeps its place. Files that vanish are remembered. Projects appear as one item.
  - **Tree:** only the user's decisions change confirmed groups. A file can be in several. Turned-down suggestions are remembered. Suggested new groups keep their names and numbers while the user works through them; they are worked out again by `index` or `refresh`.
  - **Dividing a group** (`divide`): suggests smaller groups inside a confirmed one, from its own files only. Files that fit a smaller group already there are suggested for it first. The group remembers what it was divided by; so far that is always the subject.
    - Reason: a collection often has two right answers, by subject or by type of material. Within a group of one type, only the subject is left to tell files apart. The owner's idea, 17 December 2026.
    - Tested on `Corpus/facets.txt` (4 subjects, each as leaflets, reports and letters, 4 of each). Dividing one type by subject: found 0.89, real 0.89. Dividing one subject by type, without any clues about type: found 0.63, real 0.92. Removing what the group has in common from the vectors first was tried and made no clear difference, so it is not done.
  - **Learning** (`Learner`): nearest neighbours over the confirmed files, working down the tree. It says nothing when two groups fit about equally, when the file is hardly nearer to the group than to files in general, or when it is nearest to a file the user rejected from that group.
  - Scores (`learn <set>`), 5 files confirmed per topic. Right: the share of suggestions that were right. Placed: the share of files on confirmed topics given their group.

    | Set | All topics confirmed: right, placed | One topic confirmed: right, placed | By extension, one topic: right |
    | --- | --- | --- | --- |
    | Development | 1.00, 0.79 | 0.99, 0.83 | 0.08 |
    | Held back | 1.00, 0.64 | 0.91, 0.72 | 0.06 |
    | Held back 2 | 1.00, 0.54 | 0.97, 0.54 | 0.05 |
    | Held back 3 | 0.92, 0.41 | 0.75, 0.48 | 0.04 |

  - How far to trust these: the limit on distance to files in general was chosen on the first three sets, so only held back 3 tests it, and that set had already been scored with earlier versions. A first version, tested only with every topic confirmed, looked excellent but was right 39% of the time with one topic confirmed; always test early use.
  - Known gaps: no undo of tree edits beyond the `.bak` file; two files that swap names keep each other's places; two copies of the program must not be open on one index; a rejected group comes back if over half its files change.
- **Trying it on real files:** `dotnet run -c Release --project src/FileOrganiser.Harness -- suggest "<folder>"` prints the tree of groups it would propose, the files in each, and everything left out with the reason. It reads only. `--except <path>` leaves something out; `--counts` prints numbers with no file names, folder names or words from the files. Use a copy of the files, as the safety rules say. The owner runs this outside the Claude session, because anything Claude reads leaves the computer.
- **Seen with `suggest` on 19 of the development documents:** one of the two groups mixed music, physics and games, so small collections with many topics can be merged too coarsely.
- **Experiment on grouping by type of material (17 December 2026): did not pass.** Nothing was added to the app. Pass mark, set beforehand: found 0.70, real 0.75 and 0.2 above the plain embedding, on new documents with subjects mixed, showing one level only.

  | Method | `facets` (tuned on): found, real | `facets2` (scored once): found, real | `facets2`: nearest file is the same type |
  | --- | --- | --- | --- |
  | Plain embedding | 0.24, 0.00 | 0.38, 0.40 | 71% |
  | Chosen beforehand: form clues 0.3 + small words 0.7 | 1.00, 1.00 | **0.58, 0.50** | 88% |
  | Form clues alone | 0.67, 1.00 | 0.77, 0.80 | 90% |
  | Form clues 0.5 + small words 0.5 | 0.67, 1.00 | 0.65, 1.00 | 94% |

  - *Form clues*: 17 measures, each standardised over the collection: length, words per sentence, word length, and the shares of long words, "you", "I/we", greetings and sign-offs, was/were, is/are, will/could/please, the/of/by, not/do/if, words in -ed, digits, symbols, questions and short sentences. *Small words*: the text with all but some 190 common words removed, then embedded and centred.
  - Form clues alone would have passed, but choosing them after seeing the score proves nothing; that needs a third set.
  - The clues do carry the type: 88 to 94% of files have a file of their own type nearest, against 71%. What fails is finding the types unaided.
- **Learning a type of material from examples (17 December 2026): passed, and built in.** The user makes a group, such as "Leaflets", places about four examples and says it collects a type (`about <folder> <group> type`). The group then learns from form clues and small words (0.3 and 0.7, `FormReader`) instead of the meaning. Subject and type are judged apart (`Matcher`), so a file can be suggested for one of each. Choosing one is not a rejection of the other.

  | Four examples per type, subjects mixed | Pass mark | `facets3`, scored once | `facets3`, learned from meaning |
  | --- | --- | --- | --- |
  | One type made: right, placed | 0.80, 0.50 | 0.89, 0.68 | 1.00, 0.34 |
  | All types made: right, placed | 0.85, 0.50 | 0.93, 0.63 | 1.00, 0.35 |

  - `learn facets3` gives these figures through the app's own code. Settings were chosen on `facets` and `facets2`.
  - Guessing from the examples whether a group is about subject or type failed (61% right for types, against a mark of 90%), so the user says which.
  - On the owner's medical folder, four textbook chapters led to one more being suggested, correctly, and six missed. There, most files are of that one type, so being a chapter hardly sets a file apart from the average. Not tuned for.
  - **Known weakness found on the way:** a *subject* group whose files are of mixed types learns poorly: on `facets3` 58% right and 10% placed with one subject made. Taking the small words out of the text before embedding it might help; untested.
- **Next: the window with the virtual tree.** Files without text are listed but not grouped yet; they are to be sorted by kind, name and date. Existing folder names are not yet used as evidence or as group names.
- **Dependencies so far:** PdfEngine, the owner's own PDF library, as the `engine` git submodule. It brings `bblanchon.PDFium.Win32`, `.Linux` and `.macOS` and `StbImageSharp` from NuGet. `Microsoft.ML.OnnxRuntime` runs the model and `Microsoft.ML.Tokenizers` splits text into tokens. None is meant to use the network at run time; the test with the network disabled is still to be done. ONNX Runtime's Windows builds emit diagnostic events to Windows by default, and `TextEmbedder` switches that off. Clone with `git clone --recurse-submodules`.
- **Model files** are not in git. Put both in `models/bge-small-en-v1.5/`, from https://huggingface.co/BAAI/bge-small-en-v1.5 (MIT licence, revision `5c38ec7c405ec4b44b94cc5a9bb96e735b38267a`):
  - `onnx/model.onnx`, saved as `model.onnx`: 133,093,490 bytes, SHA-256 `828e1496d7fabb79cfa4dcd84fa38625c0d3d21da474a00f08db0f559940cf35`
  - `vocab.txt`: 231,508 bytes, SHA-256 `07eced375cec144d27c900241f3e339478dec958f92fddbc551f295c992038a3`
- The solution targets .NET 10.
- To check the build: `dotnet run --project src/FileOrganiser.Harness -- selftest testdata/<new name>`. It builds a synthetic folder, including real PDF and Word files, and runs 112 checks against it. `testdata/` is not committed.

## The idea

A desktop application that organises the files on a computer: it works out file categories, proposes where files should go, and learns from the owner's accept/reject decisions.

The defining constraint is that it runs **entirely on the local machine**. No file content, file name or usage data may be sent to any server. This is the reason the project exists, not a nice-to-have.

## Design agreed so far

A pipeline of five stages:

1. **Scan** the chosen folders: path, type, size, dates.
2. **Extract** readable text from each file (PDF, Office, plain text; OCR for scans).
3. **Embed** the text with a small pre-trained embedding model that runs on a CPU.
4. **Group and predict:** cluster the embeddings to propose categories on day one, then fit a simple classifier (nearest neighbours, nearest centroid or logistic regression) on the owner's decisions.
5. **Propose and learn:** show suggested moves, apply only what is approved, log every move for undo, feed each decision back into stage 4.

Principles behind it:

- **No neural network is trained locally.** The embedding model is frozen; all learning is a small statistical model on top (transfer learning).
- **The model suggests; the user decides.** Nothing is moved without approval.
- **Precision over recall.** A wrong suggestion costs trust; a missed one costs nothing. Use a high confidence threshold and stay quiet when unsure.
- **Cheap signals first.** File extension, name patterns and folder context often decide the answer before any model is needed, and "same extension goes to the same place" is the baseline the embedding approach must beat.
- **A language model is optional.** Its only job would be naming clusters or explaining a suggestion. Ship without one first; name clusters by their most distinctive words.

The reasoning for each point is in `docs/study-guide.md`.

## Safety rules for the build

These were agreed as non-negotiable, because moving files is destructive:

- Propose moves; never apply them without explicit approval.
- Keep an undo log of every move, and make undo a first-class feature.
- Default to a dry run that only reports what it would do.
- Never touch system folders, application folders or anything outside the folders the user chose.
- During development, run only against a synthetic test folder or a copy. Never point an unfinished build at the owner's real files.

## Proving "no server"

- Model weights are downloaded once and then bundled; after that the app needs no network.
- Check every dependency for telemetry and update checks, and switch them off.
- The acceptance test is to run the finished app with the network disabled and confirm every feature works.
- Check each model's licence before distributing it.

## Change of design: a virtual tree (17 December 2026)

Proposed by the owner after trying `suggest` on real files, and agreed. **Where this differs from the decisions of 10 December below, this section applies.**

- **The app builds a virtual tree: an index of the files, arranged in groups. The files themselves stay where they are.** This replaces "files are moved, not tagged".
- The user reorganises by dragging files and groups within the tree and renaming groups. These edits are the accept/reject decisions that the learning half of stage 4 uses.
- Groups the user has confirmed stay fixed. New files are fitted around them, and changes to confirmed groups are only ever proposed.
- The tree can have several levels, and one file can appear in more than one place. "One level per run" and re-running on a category folder are no longer needed.
- **Applying the tree to the real folders is an optional later step.** The safety rules on approval, dry run and undo apply to it in full.
- The app still works only on folders the user chooses, not the whole computer, and the system folder rules stay.
- **All files below the chosen folder are used as one flat collection**, however deep. Existing folders do not influence the groups.
- **Projects** (git repositories, code projects, websites) appear as one item, and the PDF, Word, text, Markdown and LaTeX files inside them are also grouped like any others, because nothing is moved. Program files, tables and logs in projects are left out, as are folders of downloaded or generated material (`node_modules`, `bin`, `obj`, anything starting with a dot; the full list is in `WholeFolderRules`). A project may be the chosen folder; then only its documents are listed. If the tree is ever applied to the real folders, files inside projects must not be moved.
- Consequences to handle: the tree is visible only inside the app; files moved, renamed or deleted elsewhere must be found again; the index holds file names and data derived from file contents, so it is private and stays on this computer.
- Order of work: (1) group into a tree with several levels (done), (2) the stored index and learning, with confirmed groups kept fixed when files are added (done), (3) the window with the tree.

## Decisions settled (10 December 2026)

**Scope.** The user picks one root folder. Everything beneath it, at any depth, is in scope, except folders the user lists as exceptions.

**Folders that stay whole.** By default, git repositories, code projects and similar folders whose files depend on each other are detected by cheap markers (a `.git` folder, a project file, an `index.html`) and treated as one unit: moved whole or left alone, never dismantled.

**Method.** Files are moved, not tagged.

**Layout: one level per run.** A run creates one folder per category directly inside the root and nothing deeper. An existing subfolder is dismantled if it does not fit the proposed structure and kept if it does. Existing folders are also evidence: files already grouped in a named folder are free labels on day one.

**Going deeper is a new run.** To subdivide a category, the user runs the program again with that category folder as the root (for example on `music`, which may then yield `sheets` and `books`). Each run clusters only the files under its root, so the distinctions it finds are the ones that matter within that folder.

**Categories.** The program proposes categories from the content of the files; the user renames, merges or rejects them before anything moves. The number of categories adapts to the collection: a topic that is a small part of the root becomes one folder, and a topic that dominates the root is divided, provided its sub-groups are clearly distinct. The intended technique is hierarchical clustering with a cut that depends on each branch's share of the collection.

**Expandable for specialised uses.** The first version does what is generally achievable from text and file properties. The core must allow specialised analysers to be added later (for example one that reads music notation and reports the time signature). Design: every source of evidence about a file sits behind one "analyser" interface that takes a file and returns signals (text, a vector, or named properties such as "scanned"). Extension, text-layer detection and the text embedding are the first analysers; grouping and prediction work on whatever signals the analysers return and know nothing about file types. For now analysers are compiled into the app; loading third-party analysers from separate files is not planned, because it would run outside code inside a program that moves files.

**Consequences for the safety rules.**

- The undo log records folders as well as files, so undo can recreate dismantled folders, including empty ones.
- Removing an emptied folder is part of the proposal and needs approval like any move.
- If added files later justify dividing or merging categories, that is offered as a proposal, never done automatically.

## Open decisions (the owner's to make)

- [x] Which folders it may touch, and which are permanently off limits (see above)
- [x] Whether it organises by moving files, or by tagging and leaving them in place (see above)
- [x] Whether categories follow topic, project or time, or whether the user defines them first (see above)
- [x] Target platform: a Windows app, built directly in C# on .NET with no Python prototype. The embedding model runs through ONNX Runtime. The first milestone below still applies, but as a C# core library with a console harness for the dry run and the measurements; the window comes after the method is shown to beat the baseline.
- [x] The oldest or weakest machine it should run on: a two-year-old laptop with low-end integrated graphics (such as Intel). Assumed floor, to be confirmed: 8 GB of memory. Consequences: the embedding model runs on the CPU only and the graphics card is not relied on; no language model in the first version (clusters are named by their most distinctive words), though this machine could carry a small one later.
- [x] Which file types matter most at first: text documents (PDF, Word, plain text). All other files are sorted by cheap signals only (extension, name, dates) in the first version. Photos need a separate image embedding model and come later, as a new analyser. Code and CAD are covered by the "folders that stay whole" rule.
- [x] Which embedding model to use: **bge-small-en-v1.5** (BAAI, MIT licence), chosen 16 December 2026. Requirements agreed: English only; runs through ONNX Runtime on a CPU; small enough for the target laptop (roughly under a few hundred megabytes); a licence that allows bundling (such as MIT or Apache 2.0); replaceable behind the analyser interface. Runner-up for a later upgrade: granite-embedding-small-english-r2, which reads 8,192 tokens at once but has no ONNX file in its official repository.

## Suggested first milestone

Originally planned as a small Python prototype; now to be built in C# (see the platform decision above). The steps are unchanged:

1. Scan a test folder and extract text from the easy formats.
2. Embed each file and cluster the results.
3. Show the proposed groups and suggested moves (dry run only).
4. Record accept/reject decisions and refit a nearest-neighbour classifier.
5. Measure: hold out some decisions, and compare against the file-extension baseline.

A later product could keep the same model files and call them from another language through ONNX Runtime. That choice depends on the target-platform decision above.

## How the owner works

- The owner has a programming and physics background and is studying the machine-learning concepts first. Explain ML ideas properly; programming basics need no explanation.
- They prefer accuracy and a complete picture over polish, and are happy to be challenged when it leads to a better understanding. Say why a concern matters if it looks irrelevant now.
- **Ask before adding any dependency or network source, and name it specifically** (which package, which domain). Do not assume broad internet access.
- They value tools that run with nothing installed on the target machine. Keep that in mind when the platform question comes up.
- For anything public-facing in this repository (licence, contact details, commit identity), do not use a personal email address; ask the owner which address to use.

## Files

| File | Purpose |
| --- | --- |
| `HANDOVER.md` | This document |
| `docs/study-guide.md` | The concepts behind the design, with a glossary and the open decisions |
| `src/FileOrganiser.Core` | The library: `Scanning` (stage 1), `Extraction` (stage 2), `Embedding` (stage 3), `Grouping` (stage 4), `Library` (the stored index, the confirmed tree and the learning) and `Analysis` (the analyser interface and analysers). No window. |
| `engine` | PdfEngine, as a git submodule |
| `src/FileOrganiser.Harness` | Console program: `scan`, `text`, `suggest`, `index` and the other tree commands, `embed`, `measure`, `learn`, `speed`, `make-test-folder`, `selftest` |
