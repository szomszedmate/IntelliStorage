namespace IntelliStorage.Core.Learning;

// Per-file features plus the keep rates of the file's folder and parent subtree.
public sealed class FolderFeatureSpace : IFeatureSpace
{
    // How many labels a folder needs before its keep rate outweighs the global one.
    public const double PriorStrength = 5;

    // The label count is log-scaled and saturates here: beyond ~63 answers a folder is simply "well known".
    private const double MaxLog2Count = 6;

    public static IReadOnlyList<string> ExtraFeatureNames { get; } = new[]
    {
        "folder_label_count",
        "folder_keep_rate",
        "tree_label_count",
        "tree_keep_rate",
    };

    public IReadOnlyList<string> FeatureNames { get; } =
        FeatureExtractor.FeatureNames.Concat(ExtraFeatureNames).ToArray();

    public IFeatureMap Fit(IReadOnlyList<TrainingExample> trainingExamples) =>
        new Map(FeatureNames, trainingExamples);

    // Keeps: How many of the counted answers were "keep".
    private readonly record struct Tally(int Count, int Keeps)
    {
        public Tally Plus(bool keep) => new(Count + 1, Keeps + (keep ? 1 : 0));

        // The tally as it would look without one known answer, used to leave a file out of its own statistics.
        public Tally Without(bool keep) => new(Math.Max(Count - 1, 0), Math.Max(Keeps - (keep ? 1 : 0), 0));
    }

    private sealed class Map : IFeatureMap
    {
        private readonly Dictionary<string, Tally> _folders = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Tally> _subtrees = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _ownAnswer = new(StringComparer.OrdinalIgnoreCase);
        private readonly double _prior;

        public Map(IReadOnlyList<string> featureNames, IReadOnlyList<TrainingExample> examples)
        {
            FeatureNames = featureNames;

            var keeps = 0;
            foreach (var example in examples)
            {
                var keep = !example.WouldDelete;
                if (keep)
                    keeps++;

                _ownAnswer[example.Facts.Path] = keep;

                var folder = FolderOf(example.Facts.Path);
                _folders[folder] = _folders.GetValueOrDefault(folder).Plus(keep);

                // Every folder above it counts the file too, so a subtree's rate is available at any level.
                for (var ancestor = folder; ancestor.Length > 0; ancestor = FolderOf(ancestor))
                    _subtrees[ancestor] = _subtrees.GetValueOrDefault(ancestor).Plus(keep);
            }

            // With nothing labeled yet an even split is the least committal starting point.
            _prior = examples.Count == 0 ? 0.5 : (double)keeps / examples.Count;
        }

        public IReadOnlyList<string> FeatureNames { get; }

        public double[] Extract(FileFacts facts, DateTime referenceUtc)
        {
            var features = new double[FeatureNames.Count];
            var own = FileFeatureSpace.Instance.Extract(facts, referenceUtc);
            own.CopyTo(features, 0);

            var folder = FolderOf(facts.Path);
            var parent = FolderOf(folder);

            var folderTally = _folders.GetValueOrDefault(folder);

            // Use the parent's subtree, so sibling folders without answers still get a rate.
            var treeTally = parent.Length == 0
                ? _subtrees.GetValueOrDefault(folder)
                : _subtrees.GetValueOrDefault(parent);

            // A file already judged is in both tallies; predicting it must not reuse its own answer.
            if (_ownAnswer.TryGetValue(facts.Path, out var answer))
            {
                folderTally = folderTally.Without(answer);
                treeTally = treeTally.Without(answer);
            }

            var next = own.Length;
            features[next] = ScaleCount(folderTally.Count);
            features[next + 1] = ShrunkKeepRate(folderTally);
            features[next + 2] = ScaleCount(treeTally.Count);
            features[next + 3] = ShrunkKeepRate(treeTally);

            return features;
        }

        private double ShrunkKeepRate(Tally tally) =>
            (tally.Keeps + _prior * PriorStrength) / (tally.Count + PriorStrength);

        private static double ScaleCount(int count) =>
            Math.Min(Math.Log2(count + 1) / MaxLog2Count, 1);
    }

    // The containing folder, or an empty string when the path has no parent (a drive root).
    private static string FolderOf(string path)
    {
        if (string.IsNullOrEmpty(path))
            return string.Empty;

        try
        {
            return Path.GetDirectoryName(path) ?? string.Empty;
        }
        catch (ArgumentException)
        {
            return string.Empty; // A malformed path simply has no neighbourhood.
        }
    }
}
