using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Tests;

public class FolderFeatureSpaceTests
{
    private static readonly DateTime Now = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);

    private static readonly int FolderCount = Index("folder_label_count");
    private static readonly int FolderRate = Index("folder_keep_rate");
    private static readonly int TreeCount = Index("tree_label_count");
    private static readonly int TreeRate = Index("tree_keep_rate");

    private static int Index(string name) => new FolderFeatureSpace().FeatureNames.ToList().IndexOf(name);

    private static FileFacts Facts(string path) =>
        new(path, 1_000, Now.AddDays(-30), Now.AddDays(-30), Path.GetExtension(path), ScanCategory.Other, false);

    private static TrainingExample Answer(string path, bool wouldDelete) =>
        new(Now, Facts(path), wouldDelete);

    private static IFeatureMap Fit(params TrainingExample[] examples) =>
        new FolderFeatureSpace().Fit(examples);

    [Fact]
    public void ItExtendsThePerFileFeatures_WithoutDisturbingThem()
    {
        var space = new FolderFeatureSpace();
        var facts = Facts(@"C:\Users\test\Documents\a.txt");

        var extended = space.Fit(Array.Empty<TrainingExample>()).Extract(facts, Now);
        var perFile = FileFeatureSpace.Instance.Extract(facts, Now);

        Assert.Equal(FeatureExtractor.FeatureCount + 4, space.FeatureNames.Count);
        Assert.Equal(FeatureExtractor.FeatureNames, space.FeatureNames.Take(FeatureExtractor.FeatureCount));
        Assert.Equal(perFile, extended.Take(perFile.Length));
    }

    [Fact]
    public void TwentyKeepsInAFolder_PushTheTwentyFirstFilesKeepRateUp()
    {
        var folder = @"C:\Users\test\Projects\Thesis";
        var answers = Enumerable.Range(0, 20).Select(i => Answer($@"{folder}\kept{i}.txt", wouldDelete: false)).ToArray();

        var withHistory = Fit(answers).Extract(Facts($@"{folder}\new.txt"), Now);
        var withNothing = Fit().Extract(Facts($@"{folder}\new.txt"), Now);

        // This is the whole point of the feature: the same file reads differently in a folder the user has judged.
        Assert.True(withHistory[FolderRate] > 0.95, $"keep rate {withHistory[FolderRate]:0.00}");
        Assert.Equal(0.5, withNothing[FolderRate], precision: 6);
        Assert.True(withHistory[FolderCount] > withNothing[FolderCount]);
    }

    [Fact]
    public void AFileDoesNotSeeItsOwnAnswerInItsOwnFolderStatistics()
    {
        var folder = @"C:\Users\test\Downloads";
        var others = Enumerable.Range(0, 9).Select(i => Answer($@"{folder}\other{i}.zip", wouldDelete: true)).ToList();
        var odd = Answer($@"{folder}\odd.zip", wouldDelete: false);

        var map = Fit(others.Append(odd).ToArray());

        var forOdd = map.Extract(odd.Facts, Now);
        var forUnlabeled = map.Extract(Facts($@"{folder}\fresh.zip"), Now);

        // The unlabeled file is told about all ten answers; the judged one only about the nine that are not its own.
        Assert.Equal(10, LabelCount(forUnlabeled[FolderCount]));
        Assert.Equal(9, LabelCount(forOdd[FolderCount]));

        // Its own "keep" is the only thing holding that rate up, so without it the rate has to be lower.
        Assert.True(forOdd[FolderRate] < forUnlabeled[FolderRate]);

        // Nine deletes and a global keep rate of 1/10: (0 + 0.1 * 5) / (9 + 5).
        Assert.Equal(0.5 / 14, forOdd[FolderRate], precision: 6);
    }

    [Fact]
    public void OneAnswerBarelyMovesTheRate_ButManyAnswersDominateIt()
    {
        // A user who mostly deletes, so the global prior is low and a single "keep" has something to pull against.
        var elsewhere = Enumerable.Range(0, 50)
            .Select(i => Answer($@"C:\Users\test\Other\d{i}.tmp", wouldDelete: true)).ToList();
        var folder = @"C:\Users\test\Pictures";

        var single = Fit(elsewhere.Append(Answer($@"{folder}\one.jpg", wouldDelete: false)).ToArray())
            .Extract(Facts($@"{folder}\new.jpg"), Now);

        var plenty = Fit(elsewhere.Concat(Enumerable.Range(0, 40)
                .Select(i => Answer($@"{folder}\many{i}.jpg", wouldDelete: false))).ToArray())
            .Extract(Facts($@"{folder}\new.jpg"), Now);

        // Shrinkage: one answer against a near-zero prior cannot claim the folder is a keeper...
        Assert.True(single[FolderRate] < 0.25, $"one answer moved the rate to {single[FolderRate]:0.00}");

        // ...but forty of them outweigh the prior entirely.
        Assert.True(plenty[FolderRate] > 0.85, $"forty answers only reached {plenty[FolderRate]:0.00}");
    }

    /// <summary>Undoes the log scaling of the count feature, so a test can name a plain number of answers.</summary>
    private static int LabelCount(double scaled) => (int)Math.Round(Math.Pow(2, scaled * 6) - 1);

    [Fact]
    public void ASiblingFolderWithNoAnswersOfItsOwn_StillInheritsTheParentsRate()
    {
        var judged = @"C:\Users\test\Code\ProjectA";
        var fresh = @"C:\Users\test\Code\ProjectB";

        var map = Fit(Enumerable.Range(0, 12)
            .Select(i => Answer($@"{judged}\bin{i}.dll", wouldDelete: true)).ToArray());

        var features = map.Extract(Facts($@"{fresh}\bin.dll"), Now);

        Assert.Equal(0, features[FolderCount]);            // nothing judged in ProjectB itself
        Assert.True(features[TreeCount] > 0);              // but plenty under Code
        Assert.True(features[TreeRate] < 0.2, $"tree keep rate {features[TreeRate]:0.00}");
    }

    [Fact]
    public void WithoutAnyAnswers_TheNeighbourhoodFeaturesAreTheColdStartValues()
    {
        // What a freshly scanned folder produces, so training and real use see the same numbers.
        var features = Fit().Extract(Facts(@"C:\Users\test\Documents\a.txt"), Now);

        Assert.Equal(0, features[FolderCount]);
        Assert.Equal(0, features[TreeCount]);
        Assert.Equal(0.5, features[FolderRate], precision: 6);
        Assert.Equal(0.5, features[TreeRate], precision: 6);
    }

    [Fact]
    public void TheShrinkagePriorFollowsTheUsersOverallHabit()
    {
        // A user who deletes almost everything: an unseen folder should start out pessimistic, not at 50%.
        var deleters = Enumerable.Range(0, 30)
            .Select(i => Answer($@"C:\Users\test\Temp\t{i}.tmp", wouldDelete: true)).ToArray();

        var features = Fit(deleters).Extract(Facts(@"D:\Elsewhere\Untouched\x.txt"), Now);

        Assert.Equal(0, features[FolderCount]);
        Assert.True(features[FolderRate] < 0.1, $"cold-start keep rate {features[FolderRate]:0.00}");
    }

    [Fact]
    public void ADriveRootIsNotAProblem()
    {
        var map = Fit(Answer(@"C:\stray.txt", wouldDelete: true));

        var features = map.Extract(Facts(@"C:\another.txt"), Now);

        Assert.Equal(FeatureExtractor.FeatureCount + 4, features.Length);
        Assert.All(features, value => Assert.True(double.IsFinite(value)));
    }

    /// <summary>
    /// A user whose habit is purely about location: three folders they always keep, three they always clear out.
    /// Every folder gets the <em>same twenty</em> files, so the two groups are identical in size, age, extension
    /// and depth — not merely drawn from the same distribution. A per-file feature set therefore sees twenty
    /// pairs of identical inputs with opposite answers and cannot do better than a coin flip, which is what
    /// makes the comparison a fair one.
    /// </summary>
    private static List<TrainingExample> FolderHabitUser()
    {
        var random = new Random(11);
        var extensions = new[] { ".pdf", ".jpg", ".zip", ".txt", ".mp4" };

        var files = Enumerable.Range(0, 20).Select(i =>
        {
            var size = (long)Math.Pow(10, 3 + random.NextDouble() * 6);
            var days = random.Next(0, 700);
            return (Name: $"file{i}{extensions[random.Next(extensions.Length)]}", Size: size, Days: days);
        }).ToList();

        var folders = new[] { ("Keep1", false), ("Keep2", false), ("Keep3", false), ("Clear1", true), ("Clear2", true), ("Clear3", true) };
        var examples = new List<TrainingExample>();

        foreach (var (folder, wouldDelete) in folders)
        {
            foreach (var file in files)
            {
                var categories = ScanCategory.None;
                if (file.Size >= 500L * 1024 * 1024) categories |= ScanCategory.LargeFile;
                if (file.Days >= 180) categories |= ScanCategory.StaleFile;
                if (categories == ScanCategory.None) categories = ScanCategory.Other;

                var facts = new FileFacts(
                    $@"C:\Users\test\Data\{folder}\{file.Name}",
                    file.Size, Now.AddDays(-file.Days), Now.AddDays(-file.Days - 3),
                    Path.GetExtension(file.Name), categories, HasDownloadSource: false);

                examples.Add(new TrainingExample(Now, facts, wouldDelete));
            }
        }

        return examples;
    }

    [Fact]
    public void OnAFolderBasedHabit_TheNeighbourhoodFeaturesLearnWhatThePerFileOnesCannot()
    {
        var examples = FolderHabitUser();

        var perFile = CrossValidator.Evaluate(examples, featureSpace: FileFeatureSpace.Instance);
        var withFolders = CrossValidator.Evaluate(examples, featureSpace: new FolderFeatureSpace());

        Assert.NotNull(perFile);
        Assert.NotNull(withFolders);

        // Measured: 1.000 with the folder features, 0.233 without, against a 0.500 baseline.
        //
        // The per-file set landing *below* the coin flip is not a bug but the honest consequence of the setup:
        // each input appears six times with three answers each way, and holding one out leaves its own tuple
        // tilted the other way, so the network is led to the opposite label. Cross-validation refusing to
        // credit a feature set that cannot represent the habit is exactly the behaviour being checked.
        Assert.True(perFile.Accuracy <= perFile.MajorityBaselineAccuracy,
            $"per-file accuracy {perFile.Accuracy:0.00} vs baseline {perFile.MajorityBaselineAccuracy:0.00}");
        Assert.True(withFolders.Accuracy > 0.90, $"accuracy with folders {withFolders.Accuracy:0.00}");
        Assert.True(withFolders.LogLoss < 0.10, $"log loss with folders {withFolders.LogLoss:0.000}");
    }

    [Fact]
    public void OnAPerFileHabit_AddingTheNeighbourhoodFeaturesDoesNotSpoilTheResult()
    {
        // The opposite case: habits that really are about the files. The extra features carry no signal,
        // so the shrinkage has to keep them from being read as one.
        var examples = SyntheticUserTests.SyntheticUser(count: 160, seed: 1, noise: 0.05);

        var perFile = CrossValidator.Evaluate(examples, featureSpace: FileFeatureSpace.Instance);
        var withFolders = CrossValidator.Evaluate(examples, featureSpace: new FolderFeatureSpace());

        Assert.NotNull(perFile);
        Assert.NotNull(withFolders);
        // Measured: 0.900 either way, against a 0.538 baseline — the four extra inputs cost nothing here.
        Assert.True(withFolders.Accuracy >= perFile.Accuracy - 0.05,
            $"accuracy dropped from {perFile.Accuracy:0.000} to {withFolders.Accuracy:0.000}");
    }
}
