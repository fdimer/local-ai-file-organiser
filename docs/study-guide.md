# Local AI file organiser: study guide

10 December 2026

## The big picture

The organiser is a pipeline of five small stages, and only two of them are "AI" in the usual sense. Nothing in it needs a server: every stage runs on an ordinary laptop.

1. **Scan.** Walk the chosen folders and record each file's path, type, size and dates.
2. **Extract.** Pull readable text out of each file (PDF, Word, plain text; OCR for scans).
3. **Embed.** Pass the text through a small pre-trained model that returns a list of numbers, the file's *embedding*.
4. **Group and predict.** Cluster the embeddings to propose categories, then train a small classifier on the user's accept/reject decisions.
5. **Propose and learn.** Show suggested moves, apply only what the user approves, log every move so it can be undone, and feed each decision back into stage 4.

Two ideas carry the whole design:

- **We do not train a neural network.** We borrow one that someone else trained (the embedding model) and use it as a fixed measuring instrument. All the learning that happens on the user's machine is in a simple statistical model on top.
- **The model suggests; the user decides.** Moving files is destructive, so the AI never acts on its own. This also produces the training data: every approval or correction is a labelled example.

The rest of this guide covers the concepts behind stages 3 to 5, in the order you would meet them when building.

## Turning a file into numbers

A learning algorithm cannot read a file; it needs a fixed-length vector of numbers per file. Building that vector is called *feature extraction*, and there are two sources of features.

**Metadata features** are the ones you can compute without reading the content: file extension, size, age, depth in the folder tree, words in the filename. They are cheap, exact, and often decisive. An `.stl` file is a 3D model whatever it contains.

**Content features** come from an *embedding model*. This is a neural network trained on a very large body of text to map any passage to a point in a space of a few hundred dimensions (typically 384 to 1024). Training arranges that space so that passages with similar meaning land close together, even when they share no words. "Invoice for car service" and "receipt from the mechanic" end up as neighbours.

Things worth understanding about embeddings:

- **The model is frozen.** It is a deterministic function: the same text always gives the same vector. We download it once and never change it.
- **Individual dimensions mean nothing.** Only distances and directions between points carry information. Think of it as a coordinate system chosen by the training process, not by a person.
- **There is an input limit.** Small models read only the first few hundred words. Long documents are split into chunks, and the chunk vectors are averaged.
- **Vectors from different models are incompatible.** Changing the model later means re-embedding every file, so the choice is worth making carefully.
- **Images can be embedded too.** Separate models place pictures and text in one shared space, which lets photos be grouped by what they show.

Small embedding models that run on a CPU are roughly 25 to 150 MB on disk and process a document in tens of milliseconds. The field moves quickly, so we pick the specific model when we build; the concepts do not change.

## Similarity between vectors

Two files are "about the same thing" when the angle between their embedding vectors is small. The standard measure is *cosine similarity*, the normalised dot product:

```latex
\mathrm{sim}(\mathbf{a},\mathbf{b}) = \frac{\mathbf{a}\cdot\mathbf{b}}{\lVert\mathbf{a}\rVert\,\lVert\mathbf{b}\rVert} = \cos\theta
```

It runs from 1 (same direction) through 0 (unrelated) to -1 (opposite). Length is ignored on purpose: a long document and a short one on the same subject should match.

Most embedding models return unit-length vectors, in which case cosine similarity is just the dot product, and Euclidean distance and cosine similarity rank neighbours identically.

Two practical consequences:

- **Search is a nearest-neighbour lookup.** "Find files like this one" means computing the dot product against every stored vector and sorting. For tens of thousands of files that is a single matrix multiplication, done in milliseconds. No special vector database is needed at this scale.
- **High-dimensional intuition is unreliable.** In several hundred dimensions, random points are nearly all the same distance apart and nearly orthogonal. Absolute similarity values therefore mean little on their own; what matters is ranking, and a threshold tuned on real data.

## Clustering: categories without labels

Clustering solves the first-day problem: the app knows nothing about the user's categories, yet it must propose something. A clustering algorithm takes the embedding vectors alone and partitions them into groups of mutual neighbours. This is *unsupervised learning*: there are no right answers to learn from, only structure in the data.

| Algorithm | How it works | Strength | Weakness |
| --- | --- | --- | --- |
| k-means | Places k centres; assigns each point to the nearest; moves centres to the mean; repeats | Fast and simple | You must choose k in advance; every file is forced into a group |
| Agglomerative (hierarchical) | Starts with each file alone and repeatedly merges the two closest groups | Yields a tree, which matches folders and subfolders | Slower on large collections |
| HDBSCAN (density-based) | Finds dense regions and labels sparse points as noise | Chooses the number of groups itself; leaves oddities unassigned | More parameters to understand |

Points to take away:

- **There is no single correct clustering.** The same files can be split by topic, by project or by year, and the algorithm cannot know which the user wants. Clusters are a starting proposal, not a result.
- **"Unassigned" is a useful answer.** An algorithm that can leave a file alone is safer than one that must put it somewhere.
- **Clusters have no names.** The output is "group 7", not "Tax receipts". Naming comes from the most distinctive words in the group, or from a language model (covered below).
- **Visualising helps.** Methods such as UMAP or t-SNE squash the vectors to two dimensions for a scatter plot. Treat the plot as a sanity check only: distances between far-apart clumps are not meaningful.

## Classification: learning from the user

Once the user has accepted or corrected a few suggestions, the problem changes from finding structure to predicting a known answer. This is *supervised learning*: each decided file is an example (vector in, folder out), and a *classifier* learns the mapping.

Because the embedding model has already done the hard work of understanding content, the classifier can be very simple. Three candidates:

- **k-nearest neighbours.** To place a new file, find the k most similar files already filed and take the majority folder. There is no training step at all; adding an example is just storing a vector.
- **Nearest centroid.** Keep the mean vector of each folder and assign a new file to the closest mean. One vector per folder, updated with a running average.
- **Logistic regression.** Learn one weight vector per folder; the dot product with a file's embedding, passed through a squashing function, gives a probability per folder. It trains in well under a second on a few thousand examples.

The arrangement of a large frozen pre-trained model with a small trainable model on top is called *transfer learning*. It is why a useful classifier can be built from dozens of examples instead of millions.

Concepts that matter here:

- **Confidence.** A classifier outputs a score per folder, not just a winner. Low top score, or two folders nearly tied, means "ask the user"; high score means "suggest".
- **Online learning.** The model updates after each decision instead of being retrained in batches. With the simple models above this is trivial.
- **Active learning.** The files the model is least sure about are the most informative to ask about. Asking those first gets the most learning per click.
- **Overfitting.** A model with few examples can memorise accidents ("everything from March goes in Tax"). Simple models and a held-back test set are the defence.
- **Class imbalance and new classes.** Some folders will have 500 files and some 3, and the user will invent new folders at any time. The design must cope with both, which favours the nearest-neighbour style.
- **Drift.** People reorganise. Recent decisions should outweigh old ones, and a correction should override history.

Note what "learning from interaction" means in this design. The app stores the user's decisions and refits a small statistical model. It is not a neural network retraining itself, and everything it has learnt can be inspected as a table of examples.

## Where a small language model fits

A language model is optional in this app, and it has one clear job: turning a group of files into a human-readable name or explanation. Everything else works without it.

An embedding model and a language model are related but do different things. The embedding model reads text and returns a vector. A language model (LLM) reads text and writes text, one *token* (word fragment) at a time, each chosen from a probability distribution over what could come next.

Useful jobs for a local LLM:

- **Naming clusters.** Given ten filenames and snippets from a group, propose a folder name such as "Vehicle service records".
- **Explaining a suggestion.** "Suggested for Tax 2026 because it is a dated receipt from a supplier already in that folder."
- **Summarising a file** whose text is too long or messy to embed well.

What to know before relying on one:

- **It can be wrong with confidence.** An LLM produces plausible text, not verified text. Its output here is a label the user sees and can edit, never an action.
- **It is not deterministic by default.** A *temperature* setting controls randomness; set to zero, the same input gives the same output.
- **It has a context window**, a limit on how much text it can consider at once. Feed it a sample from the cluster, not every file.
- **It is the expensive component.** A small LLM is 2 to 6 GB on disk and wants a recent laptop, where the embedding model is a hundred megabytes and runs anywhere. Keeping the LLM optional keeps the app usable on older machines.

A reasonable build order is therefore: ship without an LLM, name clusters by their most distinctive words, and add LLM naming later as an enhancement.

## Measuring whether it works

A classifier is evaluated exactly like a diagnostic test, with the same four outcomes and the same trade-off. The machine-learning names differ from the clinical ones but the quantities are identical.

| Machine-learning term | Clinical equivalent | Question it answers here |
| --- | --- | --- |
| Precision | Positive predictive value | Of the moves it suggested, what fraction were right? |
| Recall | Sensitivity | Of the files that belonged in a folder, what fraction did it find? |
| Confidence threshold | Test cut-off | How sure must it be before it suggests at all? |
| Confusion matrix | 2x2 table, extended to many classes | Which folders does it mix up with which? |

For this app precision matters far more than recall. A wrong suggestion costs the user attention and trust; a missed suggestion costs nothing, because the file simply stays where it was. So the threshold is set high and the app stays quiet when unsure.

How to measure honestly:

- **Hold out a test set.** Keep some of the user's decisions aside, train on the rest, and score on the held-out part. Scoring on the training examples flatters the model.
- **Use a time split.** Train on earlier decisions and test on later ones, since that is how the app is used.
- **Compare with a dumb baseline.** "Put it where other files with the same extension went" is surprisingly strong. The embedding approach has to beat it to earn its complexity.
- **Track acceptance rate in use.** The fraction of suggestions the user accepts is a free, continuous measure of precision.

## Running it locally

A model is a file of numbers (its *parameters* or *weights*) plus a small program that multiplies inputs through them. "Local" means that file sits on the user's disk and the arithmetic runs on their processor.

**Size is arithmetic.** Disk and memory use is roughly the parameter count times the bytes per parameter. At the standard 4 bytes (32-bit floats), a 30-million-parameter embedding model is about 120 MB, and a 4-billion-parameter language model is about 16 GB.

**Quantisation shrinks it.** Storing each weight in 8 or 4 bits instead of 32 cuts the size by 4 to 8 times with a small loss of accuracy. That turns the 16 GB language model into 2 to 4 GB, which is what makes local LLMs practical.

**The runtime is separate from the model.** The model file is data; a *runtime* library executes it. The main ones, as of late 2026:

| Component | Common tools | Notes |
| --- | --- | --- |
| Embedding model | sentence-transformers (Python); ONNX Runtime (Python, C#, C++) | ONNX is a portable model format, useful for shipping inside a Windows app |
| Clustering and classifier | scikit-learn (Python) | The simple models are also easy to write by hand in any language |
| Language model (optional) | llama.cpp; Ollama | Both run quantised models on CPU or GPU |
| Text extraction | Libraries for PDF and Office formats; Tesseract for OCR | Often more engineering effort than the AI stages |

**Prototype and product can differ.** Python is the fastest way to experiment, because every component above exists as a library. A finished Windows app could keep the same model files and call them from C# through ONNX Runtime.

**What "no server" requires in practice:**

- The model weights are downloaded once (usually from the Hugging Face model hub) and then bundled with the app. After that no network access is needed.
- Some libraries send usage telemetry or check for updates by default. Each dependency must be checked and those features switched off.
- The proof is a test: run the finished app with the network disabled and confirm that every feature still works.
- Check each model's licence before distributing it. Most small embedding models allow commercial use, but not all.

## Study plan and decisions to bring

The sections above are in dependency order, so reading them in sequence over three or four sittings works. A suggested split:

1. Big picture, then features and embeddings.
2. Similarity and clustering.
3. Classification and measurement.
4. Language models and running locally.

Questions to test your understanding (answers are all in the text):

- Why can the app learn from 30 examples when the embedding model needed millions?
- Why does switching embedding model force every file to be re-processed?
- Why is a file left unassigned a better outcome than a file assigned with low confidence?
- Which component is the only one that can state something false, and how does the design contain that?
- What would you measure to show that embeddings beat a rule based on file extension?

Decisions that shape the build, worth forming a view on beforehand:

- [ ] Which folders it may touch, and which are permanently off limits
- [ ] Whether it organises by moving files, or by tagging and leaving them in place
- [ ] Whether categories follow topic, project or time, or whether the user defines them first
- [ ] Target platform: Python prototype only, or a Windows app as the end goal
- [ ] The oldest or weakest machine it should run on, which decides whether an LLM is included
- [ ] Which file types matter most at first (documents, photos, code, CAD)

## Glossary

| Term | Meaning |
| --- | --- |
| Feature | A number describing one aspect of a file, used as model input |
| Embedding | A vector, produced by a pre-trained model, that places content in a space where similar meanings are close |
| Cosine similarity | Cosine of the angle between two vectors; the standard closeness measure for embeddings |
| Unsupervised learning | Finding structure in data that has no labels (clustering) |
| Supervised learning | Learning to predict a label from examples that have one (classification) |
| Transfer learning | Reusing a large pre-trained model as a fixed base under a small trainable model |
| Online learning | Updating a model one example at a time as decisions arrive |
| Active learning | Choosing to ask the user about the cases the model is least sure of |
| Overfitting | Learning accidents of the training examples that do not generalise |
| Precision / recall | Positive predictive value / sensitivity |
| Parameters (weights) | The numbers inside a model, fixed after training |
| Quantisation | Storing weights at lower numeric precision to shrink a model |
| Inference | Running a trained model to get an output, as opposed to training it |
| Token | The word fragment a language model reads and writes |
| Context window | The maximum amount of text a language model can consider at once |
