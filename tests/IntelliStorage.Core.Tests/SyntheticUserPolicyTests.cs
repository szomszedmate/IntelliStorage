using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Tests;

public class SyntheticUserPolicyTests
{
    private static readonly DateTime Now = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);

    private static FileFacts Facts(
        string path,
        ScanCategory categories = ScanCategory.Other,
        bool downloaded = false,
        long size = 4096) =>
        new(path, size, Now.AddDays(-10), Now.AddDays(-20), Path.GetExtension(path), categories, downloaded);

    [Theory]
    [InlineData(@"C:\x\build.tmp", ScanCategory.Other, true)]
    [InlineData(@"C:\x\run.log", ScanCategory.Other, true)]
    [InlineData(@"C:\x\Temp\anything.pdf", ScanCategory.Temp, true)]
    [InlineData(@"C:\x\old-setup.exe", ScanCategory.StaleFile, true)]
    [InlineData(@"C:\x\archive.zip", ScanCategory.StaleFile, true)]
    [InlineData(@"C:\x\film.mp4", ScanCategory.LargeFile | ScanCategory.StaleFile, true)]
    [InlineData(@"C:\x\fresh-setup.exe", ScanCategory.Other, false)]
    [InlineData(@"C:\x\thesis.docx", ScanCategory.StaleFile, false)]
    [InlineData(@"C:\x\film.mp4", ScanCategory.LargeFile, false)]
    public void ThePolicyIsWhatTheDocumentationSays(string path, ScanCategory categories, bool expected)
    {
        Assert.Equal(expected, SyntheticUser.WouldDelete(Facts(path, categories)));
    }

    [Fact]
    public void WithoutNoiseEveryAnswerIsThePolicysAnswer()
    {
        var files = new[]
        {
            Facts(@"D:\work\notes.txt"),
            Facts(@"D:\work\dump.log"),
            Facts(@"D:\work\old.zip", ScanCategory.StaleFile),
        };

        var labeled = SyntheticUser.LabelExisting(files, Now, seed: 7, noise: 0);

        Assert.Equal(new[] { false, true, true }, labeled.Select(e => e.WouldDelete));
    }

    [Fact]
    public void FullNoiseFlipsEveryAnswer()
    {
        var files = new[] { Facts(@"D:\work\notes.txt"), Facts(@"D:\work\dump.log") };

        var labeled = SyntheticUser.LabelExisting(files, Now, seed: 7, noise: 1.0);

        Assert.Equal(new[] { true, false }, labeled.Select(e => e.WouldDelete));
    }

    [Fact]
    public void TheSameSeedGivesTheSameAnswersAndADifferentOneDoesNot()
    {
        // Reproducibility is the point of the seed: a figure in a write-up has to be re-derivable.
        var files = Enumerable.Range(0, 200)
            .Select(i => Facts($@"D:\work\file{i}.txt", i % 3 == 0 ? ScanCategory.StaleFile : ScanCategory.Other))
            .ToList();

        var first = SyntheticUser.LabelExisting(files, Now, seed: 1, noise: 0.2);
        var again = SyntheticUser.LabelExisting(files, Now, seed: 1, noise: 0.2);
        var other = SyntheticUser.LabelExisting(files, Now, seed: 2, noise: 0.2);

        Assert.Equal(first.Select(e => e.WouldDelete), again.Select(e => e.WouldDelete));
        Assert.NotEqual(first.Select(e => e.WouldDelete), other.Select(e => e.WouldDelete));
    }

    [Fact]
    public void LabelingKeepsTheFilesItWasGiven()
    {
        var files = new[] { Facts(@"D:\work\notes.txt"), Facts(@"D:\work\dump.log") };

        var labeled = SyntheticUser.LabelExisting(files, Now, noise: 0);

        Assert.Equal(files.Select(f => f.Path), labeled.Select(e => e.Facts.Path));
        Assert.All(labeled, e => Assert.Equal(Now, e.CapturedAtUtc));
    }

    [Fact]
    public void AGeneratedSetIsBigEnoughAndMixedEnoughToTrainOn()
    {
        // What a demonstration depends on: enough of both answers for TrainingReadiness to pass.
        var examples = SyntheticUser.Generate(250, Now, seed: 1, noise: 0.05);

        Assert.True(TrainingReadiness.Check(examples).IsReady);
        Assert.True(examples.Count(e => e.WouldDelete) >= TrainingReadiness.MinPerClass);
        Assert.True(examples.Count(e => !e.WouldDelete) >= TrainingReadiness.MinPerClass);
    }

    [Fact]
    public void AGeneratedSetIsReproducible()
    {
        Assert.Equal(
            SyntheticUser.Generate(50, Now, seed: 3, noise: 0.1).Select(e => (e.Facts.Path, e.WouldDelete)),
            SyntheticUser.Generate(50, Now, seed: 3, noise: 0.1).Select(e => (e.Facts.Path, e.WouldDelete)));
    }
}
