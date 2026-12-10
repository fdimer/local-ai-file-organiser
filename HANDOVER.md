# Handover: local AI file organiser

Written 10 December 2026 for the Claude Code session that will build this project. It records what was discussed and agreed in the planning chat, what is still undecided, and how the owner wants the work done.

## Status

- **The build started on 10 December 2026**, after the decisions below were settled with the owner.
- **Built so far: stage 1 (scan), stage 2 (extract text) and the analyser interface.** Nothing moves files yet.
  - The scanner lists the files under a root, keeps dependent folders whole, honours the user's exceptions, refuses system folders and drive roots, and leaves out links, hidden items and cloud-only files.
  - Text is read from plain text and Markdown, Word (.docx) and PDF, up to 100,000 characters per file. A PDF with no text is reported as a probable scan. Damaged or protected files are reported and skipped.
  - The cheap analysers report extension, kind, name words, a year in the name, and the existing folder. The text analyser reports the text and the "scanned" property.
- **Not yet read:** OCR for scans, Excel, PowerPoint, old .doc, RTF and OpenDocument files.
- **Next: stage 3 (embed).** It needs the owner's approval of `Microsoft.ML.OnnxRuntime` and `Microsoft.ML.Tokenizers`, and the choice of model against the requirements below.
- **Dependencies so far:** PdfEngine, the owner's own PDF library, as the `engine` git submodule. It brings `bblanchon.PDFium.Win32`, `.Linux` and `.macOS` and `StbImageSharp` from NuGet. None uses the network at run time. Clone with `git clone --recurse-submodules`.
- The solution targets .NET 10.
- To check the build: `dotnet run --project src/FileOrganiser.Harness -- selftest testdata/<new name>`. It builds a synthetic folder, including real PDF and Word files, and runs 29 checks against it. `testdata/` is not committed.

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
- [ ] Which embedding model to use. Requirements agreed: English only; runs through ONNX Runtime on a CPU; small enough for the target laptop (roughly under a few hundred megabytes); a licence that allows bundling (such as MIT or Apache 2.0); replaceable behind the analyser interface. The specific model is chosen when the embedding stage is built. This was deliberately left open because the options change month to month: look up the current small CPU-friendly models at build time instead of relying on memory.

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
| `src/FileOrganiser.Core` | The library: `Scanning` (stage 1), `Extraction` (stage 2) and `Analysis` (the analyser interface and analysers). No window. |
| `engine` | PdfEngine, as a git submodule |
| `src/FileOrganiser.Harness` | Console program: `scan`, `text`, `make-test-folder`, `selftest` |
