using System.Buffers.Binary;
using System.Text;
using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.RecycleBin;

namespace IntelliStorage.Core.Tests;

/// <summary>
/// The whole measurement channel in one piece: a scan records what the model thought, the user deletes some
/// of those files, and the Recycle Bin is read back and scored. Each part has its own tests; this one is
/// here because the parts have to agree about paths, casing and ordering across three files on disk.
/// </summary>
public class DeletionWatchPipelineTests
{
    private static readonly DateTime FirstScan = new(2026, 10, 18, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Deletion = new(2026, 10, 19, 15, 0, 0, DateTimeKind.Utc);

    private static void WriteInfoFile(string directory, string id, string originalPath, DateTime deletedAtUtc)
    {
        var characters = originalPath.Length + 1;
        var bytes = new byte[28 + characters * 2];

        BinaryPrimitives.WriteInt64LittleEndian(bytes, 2);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(8), 1024);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(16), deletedAtUtc.ToFileTimeUtc());
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), characters);
        Encoding.Unicode.GetBytes(originalPath).CopyTo(bytes.AsSpan(28));

        File.WriteAllBytes(Path.Combine(directory, $"$I{id}{Path.GetExtension(originalPath)}"), bytes);
    }

    private static ScanSnapshot Snapshot(string path, double? prediction, DateTime scannedAtUtc) =>
        new(
            new FileFacts(path, 1024, scannedAtUtc.AddDays(-100), scannedAtUtc.AddDays(-200),
                Path.GetExtension(path), ScanCategory.StaleFile, false),
            scannedAtUtc,
            prediction);

    [Fact]
    public void AScanFollowedByRealDeletionsProducesAMeasurement()
    {
        var data = Directory.CreateTempSubdirectory("intellistorage-pipeline-data-");
        var bin = Directory.CreateTempSubdirectory("intellistorage-pipeline-bin-");
        try
        {
            // A scan: four files, three of which the model thought were deletable.
            new ScanSnapshotStore(data.FullName).RecordScan(new[]
            {
                Snapshot(@"D:\Downloads\installer.exe", 0.91, FirstScan),
                Snapshot(@"D:\Downloads\old.zip", 0.77, FirstScan),
                Snapshot(@"D:\Documents\thesis.docx", 0.08, FirstScan),
                Snapshot(@"D:\Documents\notes.txt", 0.62, FirstScan),
            });

            // The user then deletes three of them. The casing differs, as it does in a real bin record.
            WriteInfoFile(bin.FullName, "AAAAAA", @"d:\downloads\INSTALLER.EXE", Deletion);
            WriteInfoFile(bin.FullName, "BBBBBB", @"D:\Downloads\old.zip", Deletion);
            WriteInfoFile(bin.FullName, "CCCCCC", @"D:\Documents\thesis.docx", Deletion);

            // ...plus one the app had never scanned, which cannot be judged either way.
            WriteInfoFile(bin.FullName, "DDDDDD", @"E:\Elsewhere\stranger.bin", Deletion);

            var outcomeStore = new DeletionOutcomeStore(data.FullName);
            var found = DeletionMatcher.Match(
                new RecycleBinReader(new[] { bin.FullName }).ReadAll(),
                new ScanSnapshotStore(data.FullName).Load(),
                outcomeStore.ReadAll());

            outcomeStore.Append(found.Scored);

            Assert.Equal(3, found.Scored.Count);
            Assert.Equal(1, found.Unscored);

            // installer.exe and old.zip were foreseen; thesis.docx was not. Two out of three.
            var accuracy = DeletionAccuracy.From(new DeletionOutcomeStore(data.FullName).ReadAll());
            Assert.Equal(3, accuracy.Count);
            Assert.Equal(2, accuracy.Predicted);
            Assert.Equal(2.0 / 3, accuracy.PredictedRate, precision: 6);
        }
        finally
        {
            data.Delete(recursive: true);
            bin.Delete(recursive: true);
        }
    }

    [Fact]
    public void RunningThePassAgainAddsNothing_AndSurvivesAnEmptiedBin()
    {
        var data = Directory.CreateTempSubdirectory("intellistorage-pipeline-data-");
        var bin = Directory.CreateTempSubdirectory("intellistorage-pipeline-bin-");
        try
        {
            new ScanSnapshotStore(data.FullName).RecordScan(new[]
            {
                Snapshot(@"D:\a.zip", 0.9, FirstScan),
            });
            WriteInfoFile(bin.FullName, "AAAAAA", @"D:\a.zip", Deletion);

            var outcomeStore = new DeletionOutcomeStore(data.FullName);
            var snapshots = new ScanSnapshotStore(data.FullName).Load();
            var reader = new RecycleBinReader(new[] { bin.FullName });

            Pass();
            Pass();
            Pass();

            Assert.Single(outcomeStore.ReadAll());

            // Emptying the bin must not lose the observation: the log is the record, the bin is only the signal.
            foreach (var file in Directory.GetFiles(bin.FullName))
                File.Delete(file);

            Pass();

            var accuracy = DeletionAccuracy.From(outcomeStore.ReadAll());
            Assert.Equal(1, accuracy.Count);
            Assert.Equal(1, accuracy.Predicted);

            void Pass() => outcomeStore.Append(
                DeletionMatcher.Match(reader.ReadAll(), snapshots, outcomeStore.ReadAll()).Scored);
        }
        finally
        {
            data.Delete(recursive: true);
            bin.Delete(recursive: true);
        }
    }

    [Fact]
    public void AFileScannedOnlyAfterItWasDeletedIsNeverScored()
    {
        var data = Directory.CreateTempSubdirectory("intellistorage-pipeline-data-");
        var bin = Directory.CreateTempSubdirectory("intellistorage-pipeline-bin-");
        try
        {
            // The same path reappears and is scanned again after the deletion; that later, better-informed
            // guess must not be credited for the earlier deletion.
            new ScanSnapshotStore(data.FullName).RecordScan(new[]
            {
                Snapshot(@"D:\a.zip", 0.99, Deletion.AddDays(1)),
            });
            WriteInfoFile(bin.FullName, "AAAAAA", @"D:\a.zip", Deletion);

            var found = DeletionMatcher.Match(
                new RecycleBinReader(new[] { bin.FullName }).ReadAll(),
                new ScanSnapshotStore(data.FullName).Load());

            Assert.Empty(found.Scored);
            Assert.Equal(1, found.Unscored);
        }
        finally
        {
            data.Delete(recursive: true);
            bin.Delete(recursive: true);
        }
    }
}
