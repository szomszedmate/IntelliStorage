using IntelliStorage.Core.Analysis;

namespace IntelliStorage.Core.Tests;

public class AnalysisOptionsStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "intellistorage-options-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_directory, "analysis-settings.json");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void WhatWasSavedComesBack()
    {
        var store = new AnalysisOptionsStore(FilePath);

        store.Save(new AnalysisOptions
        {
            LargeFileThresholdBytes = 250L * 1024 * 1024,
            StaleFileThresholdDays = 90,
            KnownTempPathFragments = new[] { @"\Temp\", @"\MyCache\" },
        });

        var loaded = new AnalysisOptionsStore(FilePath).Load();

        Assert.Equal(250L * 1024 * 1024, loaded.LargeFileThresholdBytes);
        Assert.Equal(90, loaded.StaleFileThresholdDays);
        Assert.Equal(new[] { @"\Temp\", @"\MyCache\" }, loaded.KnownTempPathFragments);
    }

    [Fact]
    public void AMissingFileGivesTheDefaults()
    {
        var defaults = new AnalysisOptions();
        var loaded = new AnalysisOptionsStore(FilePath).Load();

        Assert.Equal(defaults.LargeFileThresholdBytes, loaded.LargeFileThresholdBytes);
        Assert.Equal(defaults.StaleFileThresholdDays, loaded.StaleFileThresholdDays);
        Assert.Equal(defaults.KnownTempPathFragments, loaded.KnownTempPathFragments);
    }

    [Fact]
    public void ADamagedFileGivesTheDefaultsRatherThanAnException()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(FilePath, "{ this is not json");

        Assert.Equal(new AnalysisOptions().StaleFileThresholdDays, new AnalysisOptionsStore(FilePath).Load().StaleFileThresholdDays);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void AThresholdOfZeroOrLessIsRefused(long threshold)
    {
        // A zero-byte threshold would make every file large; a zero-day one would make every file stale,
        // and the rules would recommend deleting the disk.
        Directory.CreateDirectory(_directory);
        File.WriteAllText(
            FilePath,
            $"{{\"LargeFileThresholdBytes\":{threshold},\"StaleFileThresholdDays\":{threshold},\"KnownTempPathFragments\":[]}}");

        var loaded = new AnalysisOptionsStore(FilePath).Load();

        Assert.True(loaded.LargeFileThresholdBytes >= 1);
        Assert.True(loaded.StaleFileThresholdDays >= 1);
    }

    [Fact]
    public void BlankAndRepeatedFragmentsAreDroppedOnTheWayIn()
    {
        var store = new AnalysisOptionsStore(FilePath);

        store.Save(new AnalysisOptions
        {
            KnownTempPathFragments = new[] { @"\Temp\", "   ", @"\temp\", string.Empty, @"  \Cache\  " },
        });

        Assert.Equal(new[] { @"\Temp\", @"\Cache\" }, store.Load().KnownTempPathFragments);
    }
}
