# IntelliStorage

Intelligent storage management and disk space optimization tool for Windows — the practical part of a Bachelor's thesis

## Project structure

```
Szakdoga.sln
src/
  Szakdoga.Core/          Scanning, analysis and recommendation logic (no UI dependencies)
    Scanning/              FileSystemScanner — recursive, fault-tolerant directory walk
    Analysis/               AnalysisEngine — categorizes files (Temp / LargeFile / StaleFile)
    Recommendations/        RecommendationEngine — turns categories into an action + reason
    Models/                 FileEntry, AnalyzedFile, Recommendation, ScanCategory, ...
  Szakdoga.App/            Avalonia UI (MVVM, CommunityToolkit.Mvvm)
    ViewModels/             MainViewModel — folder picker, analyze command, results grid
    Views/                  MainWindow.axaml
tests/
  Szakdoga.Core.Tests/     xUnit tests for the Core project
```

## Requirements

- .NET 8 SDK
- Windows (the UI targets Windows via Avalonia's desktop backend)

## Build, test, run

```bash
dotnet build
dotnet test
dotnet run --project src/Szakdoga.App
```

## Current features

- Analyzes a folder and all of its contents, makes recommendations depending on a few variables.

## How analysis currently works

Each scanned file is flagged with zero or more categories:

- **Temp** — path contains a known temp/cache folder fragment (`\Temp\`, `\Cache\`, `\INetCache\`, ...)
- **LargeFile** — size ≥ 500 MB
- **StaleFile** — not accessed in ≥ 180 days

These combine into a recommendation (`Delete`, `Archive`, `Review`, or `Keep`) with a human-readable reason. See [`RecommendationEngine`](src/Szakdoga.Core/Recommendations/RecommendationEngine.cs) for the exact rules.

This is currently a simple rule-based heuristic — no duplicate detection, content analysis, or learning component yet.

## Status / roadmap

- [x] Recursive file scanning
- [x] Rule-based categorization and recommendations
- [x] Avalonia UI with folder picker and results grid
- [ ] Duplicate file detection
- [ ] Actually acting on recommendations (Recycle Bin move / archive), with dry-run and exclusion lists, with user approval
- [ ] More refined/tunable analysis rules
- [ ] Mark of the web: tracking downloaded file sources, flagging as replacable
- [ ] Neural network based recommendations
- [ ] Neural network continuously learning user's habits

## Safety principle

The application only reads and suggests — it never deletes or moves files on its own. Any future deletion/archiving feature will require explicit user approval per action.
