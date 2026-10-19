using IntelliStorage.Core.Learning;

namespace IntelliStorage.Core.Tests;

public class AiStorageTests
{
    [Fact]
    public void DefaultLocations_SitAtTheRootOfTheDriveTheAppRunsFrom()
    {
        var baseDirectory = @"S:\Projects\IntelliStorage\src\IntelliStorage.App\bin\Debug\net8.0\";

        Assert.Equal(@"S:\IntelliStorage\ai-data", AiLocations.GetDefaultDataDirectory(baseDirectory));
        Assert.Equal(@"S:\IntelliStorage\ai-settings.json", AiLocations.GetSettingsFilePath(baseDirectory));
    }

    [Fact]
    public void Load_ReturnsDefaultsWhenNoSettingsFileExists()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-settings-test-");
        try
        {
            var store = new AiSettingsStore(Path.Combine(dir.FullName, "settings.json"));

            Assert.Equal(@"X:\default", store.Load(@"X:\default").DataDirectory);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void SaveThenLoad_RoundTripsTheDataDirectory_EvenInANewFolder()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-settings-test-");
        try
        {
            var path = Path.Combine(dir.FullName, "nested", "settings.json");

            new AiSettingsStore(path).Save(new AiSettings(@"S:\my\ai-data"));

            Assert.Equal(@"S:\my\ai-data", new AiSettingsStore(path).Load(@"X:\default").DataDirectory);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Load_FallsBackToDefaultsWhenTheFileIsCorrupt()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-settings-test-");
        try
        {
            var path = Path.Combine(dir.FullName, "settings.json");
            File.WriteAllText(path, "{ not json");

            Assert.Equal(@"X:\default", new AiSettingsStore(path).Load(@"X:\default").DataDirectory);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Probe_AcceptsAWritableDirectoryAndCreatesItIfMissing()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-probe-test-");
        try
        {
            var target = Path.Combine(dir.FullName, "does", "not", "exist", "yet");

            var result = DataDirectoryProbe.Check(target);

            Assert.True(result.IsWritable);
            Assert.Null(result.Error);
            Assert.True(Directory.Exists(target));
            Assert.Empty(Directory.GetFileSystemEntries(target)); // the probe file is cleaned up
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Probe_RejectsAnEmptyDirectory(string directory)
    {
        var result = DataDirectoryProbe.Check(directory);

        Assert.False(result.IsWritable);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void Probe_ReportsAnErrorInsteadOfThrowingWhenTheDirectoryCannotBeCreated()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-probe-test-");
        try
        {
            var blockingFile = Path.Combine(dir.FullName, "iam-a-file");
            File.WriteAllText(blockingFile, "x");

            var result = DataDirectoryProbe.Check(Path.Combine(blockingFile, "sub"));

            Assert.False(result.IsWritable);
            Assert.False(string.IsNullOrEmpty(result.Error));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
