namespace IntelliStorage.Core.Learning;

/// <summary>
/// The per-file features of <see cref="FileFeatureSpace"/> plus what the user's earlier answers say about
/// the file's neighbourhood: how many files in the same folder were already judged and what share of those
/// were kept, and the same for the parent folder's whole subtree.
///
/// This is what lets "I have said keep twenty times in this folder" carry over to the twenty-first file,
/// which no per-file feature can express — <see cref="FeatureExtractor"/> only ever sees the path as a depth.
///
/// Three things keep the feature honest:
/// <list type="bullet">
/// <item>A file's own answer is removed from its own folder statistics (see <c>Tally.Without</c>), otherwise
/// the feature would simply restate the label it is supposed to predict.</item>
/// <item>The rate is shrunk towards the global keep rate in proportion to how few labels back it
/// (<see cref="PriorStrength"/>), so one answer in a folder barely moves it.</item>
/// <item>With no labels at all the count is 0 and the rate collapses to that same global prior — exactly
/// the values a freshly scanned folder produces, so training and real use agree.</item>
/// </list>
/// The count is a feature of its own precisely so the network can learn how far to trust the rate.
/// </summary>
public sealed class FolderFeatureSpace : IFeatureSpace
{
    /// <summary>How many labels a folder needs before its keep rate outweighs the global one.</summary>
    public const double PriorStrength = 5;

    /// <summary>The label count is log-scaled and saturates here: beyond ~63 answers a folder is simply "well known".</summary>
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

    /// <param name="Keeps">How many of the counted answers were "keep".</param>
    private readonly record struct Tally(int Count, int Keeps)
    {
        public Tally Plus(bool keep) => new(Count + 1, Keeps + (keep ? 1 : 0));

        /// <summary>The tally as it would look without one known answer, used to leave a file out of its own statistics.</summary>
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

            // The parent's subtree also covers this folder, which is the point: it generalises to a sibling
            // folder that has no answers of its own yet. At the top of a drive there is no parent to climb to.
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

    /// <summary>The containing folder, or an empty string when the path has no parent (a drive root).</summary>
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
