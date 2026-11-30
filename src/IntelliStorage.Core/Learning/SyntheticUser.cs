using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Learning;

// A made-up user with fixed habits, for demo and test training sets.
public static class SyntheticUser
{
    private static readonly string[] Extensions =
        { ".pdf", ".jpg", ".mp4", ".zip", ".exe", ".tmp", ".log", ".txt", ".docx" };

    // The habits: temp files, logs, old archives and installers, and large stale files go.
    public static bool WouldDelete(FileFacts facts) => WouldDelete(facts.Categories, facts.Extension);

    // The same rule from the categories and the extension alone.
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

    // Labels real files with the synthetic rule, so the features are realistic.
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

    // Invents both files and answers; fine for tests, weaker for folder features.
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

            // The draw order is part of what a seed means, so keep it fixed.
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
