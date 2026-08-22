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
    Models/                 FileEntry, AnalyzedFile, Recommendation, ScanCategory, DuplicateGroup, ...
  IntelliStorage.App/      Avalonia UI (MVVM, CommunityToolkit.Mvvm)
    ViewModels/             MainViewModel — folder picker, analyze command, results grid
    Views/                  MainWindow.axaml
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

## How analysis currently works

Each scanned file is flagged with zero or more categories:

- **Temp** — path contains a known temp/cache folder fragment (`\Temp\`, `\Cache\`, `\INetCache\`, ...)
- **LargeFile** — size ≥ 500 MB
- **StaleFile** — not accessed in ≥ 180 days

These combine into a recommendation (`Delete`, `Archive`, `Review`, or `Keep`) with a human-readable reason. See [`RecommendationEngine`](src/IntelliStorage.Core/Recommendations/RecommendationEngine.cs) for the exact rules.

Duplicate files (identical content, found via size + partial hash + full SHA-256 hash) are also flagged and recommended for deletion. See [`DuplicateFinder`](src/IntelliStorage.Core/Duplicates/DuplicateFinder.cs).

This is currently a simple rule-based heuristic — no content-aware analysis or learning component yet.

## Status / roadmap

- [x] Recursive file scanning
- [x] Rule-based categorization and recommendations
- [x] Avalonia UI with folder picker and results grid
- [x] Duplicate file detection
- [ ] Actually acting on recommendations (Recycle Bin move / archive), with dry-run and exclusion lists, with user approval
- [ ] More refined/tunable analysis rules
- [ ] Mark of the web: tracking downloaded file sources, flagging as replaceable
- [ ] Neural network based recommendations
- [ ] Neural network continuously learning user's habits

## Safety principle

The application only reads and suggests — it never deletes or moves files on its own. Any future deletion/archiving feature will require explicit user approval per action.
