using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Learning;

/// <summary>
/// A made-up user with clear habits, for filling a training set without anyone sitting through hundreds of
/// keep/delete cards.
///
/// What this is for: demonstrations, and experiments on the learning side — how many labels the network
/// needs before it is useful, and how it holds up as the answers get less consistent. The tests use it the
/// same way.
///
/// What it is not: evidence about a real user. The labels come from <see cref="WouldDelete"/>, a fixed
/// rule, so a model trained on them has learnt that rule. An accuracy measured this way says "the network
/// can learn a consistent policy from this many examples" — never "the network predicts this user". Any
/// number taken from here has to be reported with that sentence attached.
/// </summary>
public static class SyntheticUser
{
    private static readonly string[] Extensions =
        { ".pdf", ".jpg", ".mp4", ".zip", ".exe", ".tmp", ".log", ".txt", ".docx" };

    /// <summary>
    /// The habits: throwaway extensions and temp folders go, big old files and old downloads go, the rest
    /// stays. Deliberately a mixture of things the rules also spot and things only a person would know,
    /// so the network has something to learn that the rule engine does not already say.
    /// </summary>
    public static bool WouldDelete(FileFacts facts) => WouldDelete(facts.Categories, facts.Extension);

    /// <param name="categories">What the rules made of the file.</param>
    /// <param name="extension">With the dot, in any case.</param>
    public static bool WouldDelete(ScanCategory categories, string extension)
    {
        var stale = categories.HasFlag(ScanCategory.StaleFile);
        var large = categories.HasFlag(ScanCategory.LargeFile);
        var temp = categories.HasFlag(ScanCategory.Temp);
        extension = extension.ToLowerInvariant();

        return extension is ".tmp" or ".log" ||
               temp ||
               (extension is ".zip" or ".exe" && stale) ||
               (large && stale);
    }

    /// <summary>
    /// Labels files that really exist, which is the form worth using for anything but a quick smoke test:
    /// the sizes, dates, extensions and — above all — the folder neighbourhoods are real, so the features
    /// the model fits are the ones it will meet again. Only the answers are invented.
    /// </summary>
    /// <param name="noise">
    /// Fraction of answers flipped, standing in for a real person's inconsistency. 0.05 is a reasonable
    /// imitation of someone who means well.
    /// </param>
    public static IReadOnlyList<TrainingExample> LabelExisting(
        IReadOnlyList<FileFacts> files,
        DateTime nowUtc,
        int seed = 1,
        double noise = 0.05)
    {
        var random = new Random(seed);

        return files
            .Select(facts => new TrainingExample(nowUtc, facts, Decide(facts, random, noise)))
            .ToList();
    }

    /// <summary>
    /// Invents the files as well as the answers. Good enough for a test of the training chain, but the
    /// paths are all siblings in two folders, so the folder-neighbourhood features stay flat — prefer
    /// <see cref="LabelExisting"/> when real files are available.
    /// </summary>
    public static IReadOnlyList<TrainingExample> Generate(
        int count,
        DateTime nowUtc,
        int seed = 1,
        double noise = 0.05)
    {
        var random = new Random(seed);
        var examples = new List<TrainingExample>(count);

        for (var i = 0; i < count; i++)
        {
            var extension = Extensions[random.Next(Extensions.Length)];
            var size = (long)Math.Pow(10, 3 + random.NextDouble() * 6.3);   // 1 KB .. ~2 GB
            var daysSinceAccess = random.Next(0, 700);
            var inTempFolder = random.NextDouble() < 0.15;

            var categories = ScanCategory.None;
            if (inTempFolder) categories |= ScanCategory.Temp;
            if (size >= 500L * 1024 * 1024) categories |= ScanCategory.LargeFile;
            if (daysSinceAccess >= 180) categories |= ScanCategory.StaleFile;
            if (categories == ScanCategory.None) categories = ScanCategory.Other;

            // The answer is drawn before the download flag, and both before the file is built. The order
            // the random numbers come out in is what makes a seed mean one particular set, so it is part of
            // the contract here, not an implementation detail to tidy up.
            var answer = WouldDelete(categories, extension);
            if (random.NextDouble() < noise)
                answer = !answer;

            var hasDownloadSource = extension is ".zip" or ".exe" && random.NextDouble() < 0.7;

            var facts = new FileFacts(
                $@"C:\Users\test\{(inTempFolder ? "Temp" : "Documents")}\file{i}{extension}",
                size,
                nowUtc.AddDays(-daysSinceAccess),
                nowUtc.AddDays(-daysSinceAccess - 5),
                extension,
                categories,
                hasDownloadSource);

            examples.Add(new TrainingExample(nowUtc, facts, answer));
        }

        return examples;
    }

    private static bool Decide(FileFacts facts, Random random, double noise)
    {
        var answer = WouldDelete(facts);

        return random.NextDouble() < noise ? !answer : answer;
    }
}
