# Handover: local AI file organiser

Written 10 December 2026 for the Claude Code session that will build this project. It records what was discussed and agreed in the planning chat, what is still undecided, and how the owner wants the work done.

## Status

- **No code exists yet.** This repository holds only this handover and the study guide.
- The owner is reading `docs/study-guide.md` over the coming days and plans to start the build in the following weeks.
- **Start by asking where the owner is up to in the study guide and which of the open decisions below they have settled.** Do not start coding before that conversation.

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

## Open decisions (the owner's to make)

- [ ] Which folders it may touch, and which are permanently off limits
- [ ] Whether it organises by moving files, or by tagging and leaving them in place
- [ ] Whether categories follow topic, project or time, or whether the user defines them first
- [ ] Target platform: Python prototype only, or a Windows app as the end goal
- [ ] The oldest or weakest machine it should run on, which decides whether a language model is included
- [ ] Which file types matter most at first (documents, photos, code, CAD)
- [ ] Which embedding model to use. This was deliberately left open because the options change month to month: look up the current small CPU-friendly models at build time instead of relying on memory.

## Suggested first milestone

A small Python prototype, sized for a weekend:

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
