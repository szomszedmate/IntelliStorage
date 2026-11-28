# IntelliStorage

Intelligent storage management and disk space optimization tool for Windows — the practical part of a Bachelor's thesis

## Project structure

```
IntelliStorage.sln
src/
  IntelliStorage.Core/    Scanning, analysis and recommendation logic (no UI dependencies)
    Scanning/              FileSystemScanner — recursive, fault-tolerant directory walk
    Analysis/               AnalysisEngine — categorizes files (Temp / LargeFile / StaleFile / Duplicate)
    Duplicates/             DuplicateFinder — size + partial hash + full hash duplicate detection
    Recommendations/        RecommendationEngine — turns categories into an action + reason
    Learning/               The neural network: features, training data, training, prediction
    RecycleBin/             Reads the Recycle Bin to see which deletions the model had predicted
    Safety/                 ProtectedPaths — the locations deletion is refused for
    IO/                     Access-time-safe reading, append-only logs, preview copies
    Models/                 FileEntry, AnalyzedFile, Recommendation, ScanCategory, DuplicateGroup, ...
  IntelliStorage.App/      Avalonia UI (MVVM, CommunityToolkit.Mvvm)
    ViewModels/             MainViewModel — analysis tab; AiViewModel — training and model tab
    Views/                  MainWindow.axaml, AiView.axaml
tests/
  IntelliStorage.Core.Tests/  xUnit tests for the Core project
```

## Requirements

- .NET 8 SDK
- Windows (the UI targets Windows via Avalonia's desktop backend)

## Build, test, run

```bash
dotnet build
dotnet test
dotnet run --project src/IntelliStorage.App
```

## Current features

- Analyzes a folder and all of its contents, makes recommendations depending on a few variables.
- Flags duplicates by content, and files that came from the web (mark of the web) as re-downloadable.
- Search box on the Analysis tab: filters the results by file name.
- Files are picked out for deletion either one by one with the tick box, or in bulk by recommendation.
- Deletion moves the files to the Recycle Bin, skips the ones another program has open, and reports per file
  what happened. Protected locations are refused outright — see the safety principle below.
- The last deletion can be undone from inside the app: the files go back where they were, and the rows back
  into the grid. Nothing is overwritten on the way back.
- **AI cleanup**: one button deletes everything in a folder or drive the network is sure enough about,
  without asking per file. Runs in the background, can be stopped, and the whole run undoes as one.
- A long scan can be stopped, and only one tab scans at a time.
- A whole drive can be analyzed: pick it in the dialog, or type the path (`D:\`) into the box.
- The AI tab samples the folder instead of reading all of it — a random walk that stops at a chosen number
  of files, so training can start on a whole drive in seconds. The Analysis tab still reads everything.
- Training never offers a file deletion would refuse (the Windows folder, `pagefile.sys`, installed
  programs), because the answer could never be acted on.
- The analysis thresholds (large from, stale after, the temp and cache path fragments) are editable in the
  UI and saved between runs.
- A neural network, trained on the user's own answers, gives its separate opinion on every file.
- Measures itself two ways: against fresh answers during training, and against the files the user really
  deleted (read from the Recycle Bin, only counting predictions recorded before the deletion).

## Demonstrating it without labeling files by hand

The network learns from keep/delete answers, and a useful model needs a few hundred of them — which is a
long evening with the training cards. For a demonstration there is a synthetic shortcut:

```bash
# invented files, a balanced set — the strongest model, best for showing the UI working
IntelliStorage.App.exe --seed-demo --count 300

# real files, labeled by the same policy — realistic features, but a weaker model
IntelliStorage.App.exe --seed-demo --folder "D:\" --count 300
```

Measured on one machine: the invented set cross-validates at 95% against a 50% baseline, while labeling
real files off a whole drive gave 60-70% across two seeds. Real feature distributions are simply harder to
learn from than invented ones, so the invented set is the better demonstration and the real one the more
honest illustration. The folder scan is sampled, so a whole drive takes seconds.

It writes `training-data.jsonl` and `model.json` into the normal data directory with `-demo` appended
(`--data` overrides it), then prints the cross-validated accuracy. Point the AI tab's data directory at it
and the model is loaded; the Analysis tab's AI columns fill in. Real answers are never touched, because the
demo set lives in a directory of its own. The app does not start a window in this mode.

`--folder` needs a folder that actually has old and large files in it: a source tree has nothing the policy
would delete (9 files out of 205 here), and the resulting set is too one-sided to learn from — the command
says so when that happens. Even so the sample is balanced to at most three-to-one, because a set that is
95% "keep" teaches the network to answer "keep", which scores well and demonstrates nothing.

**What this is and is not.** The labels come from [`SyntheticUser`](src/IntelliStorage.Core/Learning/SyntheticUser.cs),
a fixed rule. A model trained on them has learnt that rule, so an accuracy measured this way says "the
network can learn a consistent policy from this many examples" — never "the network predicts this user".
Useful for a demonstration, for the learning curve and for the noise experiments; not evidence about
anybody's habits, and any figure taken from it needs that sentence next to it. The Recycle Bin measurement
cannot be faked at all: it watches real deletions, so it stays empty until there are some.

## How analysis currently works

Each scanned file is flagged with zero or more categories:

- **Temp** — path contains a known temp/cache folder fragment (`\Temp\`, `\Cache\`, `\INetCache\`, ...)
- **LargeFile** — size ≥ 500 MB
- **StaleFile** — not accessed in ≥ 180 days

These combine into a recommendation (`Delete`, `Archive`, `Review`, or `Keep`) with a human-readable reason. See [`RecommendationEngine`](src/IntelliStorage.Core/Recommendations/RecommendationEngine.cs) for the exact rules.

Duplicate files (identical content, found via size + partial hash + full SHA-256 hash) are flagged as a
group, not one by one. See [`DuplicateFinder`](src/IntelliStorage.Core/Duplicates/DuplicateFinder.cs). Within
a group exactly one copy is recommended for keeping and the rest for deletion — recommending every copy and
leaving the user to untick one is how identical content becomes no content. The copy kept is the one that did
not come from the web, then the oldest. A group with a copy in a protected location is left alone entirely:
the same runtime DLL shipped by two programs is byte-identical and needed twice, so "a copy exists
elsewhere" says nothing about whether this one can go.

These rules are deliberately simple. The two thresholds and the temp folder list are not findings, just
judgement calls, so they are editable under "Analysis rules" on the Analysis tab and saved to
`analysis-settings.json` next to the AI settings; the defaults above are what a fresh install uses.

`Archive` is **advisory only**: the rules point out large files worth moving off the disk by hand, but
nothing archives them, and `Archive` is deliberately absent from the bulk-marking dropdown — marking means
marking for deletion, so offering it there would have been one click to delete exactly the files the rules
said to keep for later.

The learning side is separate: the network on the AI tab is trained on the user's own keep/delete answers
and gets its own columns in the results grid. Its verdict is advisory too — it never overrides the
rule-based action that marking and deleting work from.

### Scanning a folder, and sampling one

The analysis walks the whole tree: the point there is to see everything on the disk.

The AI tab does not. Nobody labels more than a few hundred cards, so reading a million files first is time
spent for nothing — it takes a **random walk and stops** at the number of files set on the tab (3000 by
default), which brings the first card up in seconds even on a whole drive. The walk picks the next
directory at random and shuffles the files in it, because a depth-first walk cut short would return a few
thousand files from one branch, which is a sample of one corner of the disk and nothing like the disk.

The training scan also leaves out everything deletion would refuse: the Windows and Program Files folders,
the files sitting in the system drive's root (`pagefile.sys` and the boot files), program data, and
installation directories found anywhere. A card asking "would you delete `kernel32.dll`?" is a question the
app would refuse to act on whatever the answer, so it is not worth a click, and the label would teach the
network about files it can never touch. Pointing training at a protected folder says so instead of
offering nothing. The Analysis tab still lists those files — there the point is to see everything on the
disk, only not to delete it.

The filter runs inside the walk rather than on its results, which matters once the scan is capped: files
thrown away afterwards would already have eaten the budget, and a sampled scan of `C:\` would come back
with a few thousand Windows files and nothing to judge.

Worth being precise about what that is: a random walk stopped early, spread across the tree, but **not a
uniform random sample** of it — directories with few files are over-represented, because a directory is
picked before a file in it is. A uniform sample would mean enumerating everything first, which is the cost
this avoids. [`ScanOptions.Seed`](src/IntelliStorage.Core/Scanning/ScanOptions.cs) makes a sample
repeatable; without one, two scans of the same folder show different files, which is what you want when
labeling in several sittings.

**Junctions and directory symlinks are not followed**, by either scan. `C:\Users\All Users` points at
`C:\ProgramData`, so following it would walk a protected tree under a path that does not look protected —
and would hand back every file in it twice, under two names, which the duplicate finder would then report
as identical content (correctly) and recommend deleting. Junction cycles would also never terminate. A file
behind a link is still reached by scanning the place it really lives.

## Status / roadmap

- [x] Recursive file scanning
- [x] Rule-based categorization and recommendations
- [x] Avalonia UI with folder picker and results grid
- [x] Duplicate file detection
- [x] Mark of the web: tracking downloaded file sources, flagging as replaceable
- [x] Neural network based recommendations
- [x] Neural network continuously learning user's habits (training sessions, agreement and deletion tracking)
- [x] Picking files out by hand, and protected locations deletion refuses to touch
- [x] Carrying out the deletion: a move to the Recycle Bin, with a per-file report
- [x] Undoing the last deletion from inside the app
- [x] Stopping a long scan, and one scan at a time across the two tabs
- [x] Thresholds editable from the UI
- [ ] Tests for the view models (see below)

### What is left before it is finished

1. **Tests for the view models.** All the tests cover Core; the marking, filtering, undo and deletion
   orchestration in `MainViewModel` has none, and there is no test project for the App at all. The
   file-system side is already behind [`IDeletableFileSystem`](src/IntelliStorage.Core/IO/DeletableFileSystem.cs)
   and the folder picker behind `IFolderPickerService`, so this needs a project, not a redesign.
2. **Archiving.** Decided, not implemented: `Archive` stays a recommendation the user acts on by hand, and
   is kept out of bulk marking. Implementing it (a move to a chosen folder, or a ZIP) is still open.
3. **Undo across restarts.** The undo button covers the current session only. An earlier run's files are
   still in the Recycle Bin, where Explorer can restore them.

## AI cleanup

The Analysis tab has a second, blunter way to act on the model: **AI cleanup** walks the selected folder (a
whole drive included), scores every file, and deletes the ones it is sure enough about — without showing
the list first. It is the most destructive thing in the program, so it is built out of the parts that
already refuse to do damage rather than beside them:

- Every deletion goes through [`DeletionRunner`](src/IntelliStorage.Core/Safety/DeletionRunner.cs), so the
  Recycle Bin and never `File.Delete`, the protected-location check at the moment of deletion, files
  another program has open skipped, and a per-file account of what happened.
- Protected trees are pruned from the walk, so a file in them is never even scored. A high score cannot
  outvote the protected-location check — the two are not weighed against each other.
- A file the model has **no** opinion about is left alone. A missing score is not a quiet "keep".
- The run is undoable as a single run, however many files it touched, by the same Undo button.
- The deleted paths go to [`AppDeletionLog`](src/IntelliStorage.Core/RecycleBin/AppDeletionLog.cs), so the
  model is never scored against deletions it caused itself.
- It runs in the background — scoring a whole drive takes minutes — and stopping it leaves a known state:
  everything before the stop is in the Recycle Bin and reported, nothing after it was touched.

### The aggressivity dial

One slider, because one slider is what anyone will actually set. What it controls is the probability a file
has to reach before it is deleted, and the mapping is deliberately pessimistic
([`CleanupPolicy`](src/IntelliStorage.Core/Safety/CleanupPolicy.cs)):

| Aggressivity | The network must be at least | |
|---|---|---|
| 0 | — | deletes nothing at all, an off switch that cannot be misread |
| 50 (default) | 75% sure | |
| 100 | 50% sure | the network's own threshold, the point where it merely leans towards deleting |

So the top of the dial is the model's own verdict and no looser, and everything below it asks for *more*
certainty than the model itself needs. The slider's number is shown next to it in words ("deletes files the
network is at least 75% sure about"), because "aggressivity: 70" on its own tells the user nothing.

### What it cannot promise

The model is trained on a few hundred of the user's own answers, and this is the one place where its being
wrong is not caught by a human reading the list. What catches a mistake here is the Recycle Bin, the undo
button, and the protected-path list — not the confidence number. A high threshold reduces how often it is
wrong; it does not make it right, and a confident model trained on inconsistent answers is confidently
wrong. Which is the argument for using it on a folder whose contents the user already has a feel for,
rather than on `C:\` the first time the model is trained.

## Safety principle

The application only reads and suggests — it never deletes or moves files on its own, and nothing is
deleted without explicit per-run approval.

When it does delete, it moves files to the **Recycle Bin**, never with `File.Delete`. A recommendation
engine is allowed to be wrong, so every deletion it causes has to stay reversible.

On top of that, deletion is refused outright for some locations, whatever the rules or the network think of
the files in them. [`ProtectedPaths`](src/IntelliStorage.Core/Safety/ProtectedPaths.cs) covers three kinds:

- **The system locations**, as a fixed list: the Windows and Program Files folders, shared program data, the
  root of the system drive, the folders Windows manages itself (`$Recycle.Bin`,
  `System Volume Information`), and IntelliStorage's own install and data directories — the model and the
  training answers look exactly like what the rules recommend deleting.
- **The folders programs keep their own data in** (`AppData\Roaming`, `AppData\Local`). A settings file, a
  licence key or a game save can be untouched for years and still be the only copy of something the user
  would miss immediately, which is precisely what the stale-file rule picks out. The cache folders inside
  them are exempt (`Temp`, `Cache`, `INetCache`, `GPUCache`, ...) — a program's cache is rebuilt the next
  time it runs, and it is the biggest easy win on a typical disk.
- **Installation directories anywhere on the machine**, recognised by what is in a directory rather than by
  its path, so a Steam library on a second drive or a portable tool in `D:\Tools` is covered too. The signal
  is a native library (`.dll` and friends) in the directory or up to three levels above the file. An `.exe`
  on its own deliberately does not count: otherwise a Downloads folder with one installer in it would become
  undeletable. See [`ProgramDirectoryProbe`](src/IntelliStorage.Core/Safety/ProgramDirectoryProbe.cs).

Files in these places are still analyzed and listed, because a 4 GB installer under Program Files is worth
knowing about; they just show a lock instead of a tick box. The check runs twice — when a file is marked,
and again in [`DeletionRunner`](src/IntelliStorage.Core/Safety/DeletionRunner.cs) at the moment of deletion,
because the marks were made earlier and the protected set can change in between.

At deletion time each file is also checked for being **open in another program** and skipped if it is, and
one file failing never stops the rest: the report says what happened to every path. The last deletion can
be put back with one button ([`RecycleBinRestorer`](src/IntelliStorage.Core/RecycleBin/RecycleBinRestorer.cs)),
which moves each file out of the bin and back to where it was — never overwriting a file that exists there
again, and dropping the restored paths from the log below, so a file that is back is not counted as deleted. Deletions the app made
itself are written to [`AppDeletionLog`](src/IntelliStorage.Core/RecycleBin/AppDeletionLog.cs) and excluded
from the Recycle Bin measurement — they followed the model's own recommendation, and counting them would let
it mark its own homework.

### What this does not protect against

The guards above are about *locations*. They cannot tell that a file somewhere ordinary is load-bearing: a
data file a program reads from the user's Documents folder, a single-executable portable tool with no
libraries next to it, a VM disk image, a project's `node_modules`. The Recycle Bin, the per-run
confirmation and the fact that nothing is ever deleted automatically are what cover that case, not the
protected-path list.
