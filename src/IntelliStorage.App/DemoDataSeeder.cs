using IntelliStorage.Core.Analysis;
using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.Safety;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.App;

/// <summary>
/// Fills a data directory with a synthetic training set and a model trained on it, so the AI tab has
/// something to show without anyone answering hundreds of keep/delete cards first.
///
/// Runs without the UI (see <see cref="Program"/>) and writes to a directory of its own, so a real user's
/// answers are never mixed with invented ones. The AI tab then needs pointing at that directory.
///
/// The labels come from <see cref="SyntheticUser"/>, which is a fixed rule and not a person: the model
/// this produces has learnt that rule. Fine for showing how the app behaves; not evidence about anybody's
/// habits, and the numbers it prints carry the same caveat.
/// </summary>
public static class DemoDataSeeder
{
    public sealed record Options(
        string DataDirectory,
        string? Folder = null,
        int Count = 250,
        int Seed = 1,
        double Noise = 0.05);

    /// <summary>Writes the training set and the model. Returns what to print, and whether it worked.</summary>
    public static (bool Succeeded, string Output) Run(Options options)
    {
        var lines = new List<string>();
        var now = DateTime.UtcNow;

        IReadOnlyList<TrainingExample> examples;

        if (!string.IsNullOrWhiteSpace(options.Folder))
        {
            if (!Directory.Exists(options.Folder))
                return (false, $"The folder was not found: {options.Folder}");

            // Real files: the sizes, dates and folder neighbourhoods the model fits are then the ones it
            // will meet again at the demonstration.
            //
            // Sampled, so that pointing this at a whole drive takes seconds rather than minutes. The
            // budget is well above the number of labels wanted, because the balancing below needs enough
            // candidates to find the rarer answer among them.
            var budget = Math.Max(2_000, options.Count * 40);
            var entries = new FileSystemScanner()
                .ScanAsync(options.Folder, progress: null, cancellationToken: default,
                    new ScanOptions(MaxFiles: budget, Seed: options.Seed, SkipDirectory: SkipDirectory, SkipFile: SkipFile))
                .GetAwaiter().GetResult();
            if (entries.Count == 0)
                return (false, $"No readable files in {options.Folder}.");

            var analyzed = new AnalysisEngine().Analyze(entries);
            var facts = analyzed.Select(FileFacts.From).ToList();

            var labeled = SyntheticUser.LabelExisting(facts, now, options.Seed, options.Noise);
            examples = Balance(labeled, options.Count);

            var deletable = labeled.Count(e => e.WouldDelete);
            lines.Add($"Sampled {entries.Count} files from {options.Folder}; the policy would delete {deletable} of them.");
            lines.Add($"Took {examples.Count} of them, as even a mix of the two answers as the folder allows.");

            if (deletable < TrainingReadiness.MinPerClass)
            {
                lines.Add(string.Empty);
                lines.Add($"That folder has almost nothing the policy would delete, so there is not enough to learn from.");
                lines.Add("Try a folder with old and large files in it (Downloads, a media library), or drop --folder");
                lines.Add("to use invented files instead.");
                return (false, string.Join(Environment.NewLine, lines));
            }
        }
        else
        {
            examples = SyntheticUser.Generate(options.Count, now, options.Seed, options.Noise);
            lines.Add($"Invented {examples.Count} files and labeled them.");
            lines.Add("Note: invented paths, so the folder-neighbourhood features stay flat — but measured on this");
            lines.Add("machine this set still trains the stronger model. --folder is more realistic and harder to learn.");
        }

        var deleteCount = examples.Count(e => e.WouldDelete);
        lines.Add($"Answers: {examples.Count - deleteCount} keep, {deleteCount} would delete, {options.Noise:P0} of them flipped as inconsistency.");

        var readiness = TrainingReadiness.Check(examples);
        if (!readiness.IsReady)
            return (false, string.Join(Environment.NewLine, lines.Append(readiness.Message)));

        var store = new TrainingDataStore(options.DataDirectory);
        foreach (var example in examples)
            store.Append(example);

        lines.Add($"Wrote {store.FilePath}");

        var modelPath = Path.Combine(options.DataDirectory, "model.json");
        var result = ModelTrainer.TrainAndSave(examples, modelPath, now);

        if (!result.Succeeded)
            return (false, string.Join(Environment.NewLine, lines.Append($"Training failed: {result.Message}")));

        lines.Add($"Wrote {modelPath}");
        lines.Add(result.Message);
        lines.Add(string.Empty);
        lines.Add($"Now point the AI tab's data directory at: {options.DataDirectory}");
        lines.Add("These answers are synthetic. Say so if anyone asks what the model learnt from.");

        return (true, string.Join(Environment.NewLine, lines));
    }

    /// <summary>
    /// Picks at most <paramref name="count"/> examples with as even a split between the two answers as the
    /// set allows.
    ///
    /// Needed because a real folder is nothing like balanced: a source tree has hundreds of files the
    /// policy keeps and a handful it deletes, and a network trained on that learns to answer "keep" to
    /// everything — which scores well and demonstrates nothing. Within each answer the files are taken
    /// spread out rather than in order, because a scan arrives folder by folder and the first N would all
    /// come from one corner of the tree.
    ///
    /// The cost: the proportion of deletable files is no longer the folder's own. That makes the accuracy
    /// of a model trained on this a statement about telling the two kinds apart, not about how often the
    /// app would be right on that disk.
    /// </summary>
    /// <summary>
    /// The protected locations, left out of the demo set for the same reason the training tab leaves them
    /// out: the app would refuse to delete them, so a label on one teaches the model about files it can
    /// never act on.
    /// </summary>
    private static readonly ProtectedPaths Protected = ProtectedPaths.ForThisMachine(AppContext.BaseDirectory);

    private static bool SkipDirectory(string path) => !Protected.AllowsDirectoryContents(path);

    private static bool SkipFile(string path) => !Protected.Allows(path);

    /// <summary>At worst one answer in four is the rarer one, so the set is always worth training on.</summary>
    private const int MaxImbalanceRatio = 3;

    private static IReadOnlyList<TrainingExample> Balance(IReadOnlyList<TrainingExample> labeled, int count)
    {
        var deleted = labeled.Where(e => e.WouldDelete).ToList();
        var kept = labeled.Where(e => !e.WouldDelete).ToList();

        var (minority, majority) = deleted.Count <= kept.Count ? (deleted, kept) : (kept, deleted);

        // Take as much of the rarer answer as there is, up to half the target, then fill with the other —
        // but never more than MaxImbalanceRatio times as much, even if that means a smaller set than asked
        // for. A bigger set that is 95% one answer teaches the network to say that answer.
        var fromMinority = Math.Min(minority.Count, count / 2);
        var fromMajority = Math.Min(majority.Count, Math.Min(count - fromMinority, fromMinority * MaxImbalanceRatio));

        return Spread(minority, fromMinority).Concat(Spread(majority, fromMajority)).ToList();
    }

    private static IEnumerable<TrainingExample> Spread(List<TrainingExample> from, int take)
    {
        if (take >= from.Count)
            return from;

        var step = (double)from.Count / take;
        return Enumerable.Range(0, take).Select(i => from[(int)(i * step)]);
    }

    /// <summary>
    /// Parses the command line. Returns null when <c>--seed-demo</c> is absent, which is the normal case
    /// and means "start the app".
    /// </summary>
    public static Options? TryParse(string[] args, string appBaseDirectory, out string? error)
    {
        error = null;

        if (!args.Any(a => string.Equals(a, "--seed-demo", StringComparison.OrdinalIgnoreCase)))
            return null;

        var options = new Options(DefaultDirectory(appBaseDirectory));

        for (var i = 0; i < args.Length; i++)
        {
            var value = i + 1 < args.Length ? args[i + 1] : null;

            switch (args[i].ToLowerInvariant())
            {
                case "--seed-demo":
                    break;

                case "--data" when value is not null:
                    options = options with { DataDirectory = value };
                    i++;
                    break;

                case "--folder" when value is not null:
                    options = options with { Folder = value };
                    i++;
                    break;

                case "--count" when int.TryParse(value, out var count):
                    options = options with { Count = Math.Max(TrainingReadiness.MinTotal, count) };
                    i++;
                    break;

                case "--seed" when int.TryParse(value, out var seed):
                    options = options with { Seed = seed };
                    i++;
                    break;

                case "--noise" when double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var noise):
                    options = options with { Noise = Math.Clamp(noise, 0, 1) };
                    i++;
                    break;

                default:
                    error = $"Unexpected argument: {args[i]}{Environment.NewLine}{Usage}";
                    return options;
            }
        }

        return options;
    }

    /// <summary>Next to the real data directory, never inside it.</summary>
    public static string DefaultDirectory(string appBaseDirectory) =>
        AiLocations.GetDefaultDataDirectory(appBaseDirectory) + "-demo";

    public const string Usage = """
        Usage: IntelliStorage.App --seed-demo [options]

          --folder <path>   Label real files from this folder instead of invented ones (recommended).
          --data <path>     Where to write the training set and the model. Defaults to the
                            normal data directory with "-demo" appended.
          --count <n>       How many labeled files to produce. Default 250.
          --seed <n>         Random seed, for a repeatable set. Default 1.
          --noise <0..1>    Fraction of answers flipped, imitating inconsistency. Default 0.05.
        """;
}
