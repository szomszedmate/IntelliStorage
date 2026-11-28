using IntelliStorage.Core.Safety;

namespace IntelliStorage.Core.Tests;

public class ProtectedPathsTests
{
    private static ProtectedPaths Paths(string? systemDriveRoot = null) => new(
        new[]
        {
            new ProtectedRoot(@"C:\Windows", "the Windows system folder"),
            new ProtectedRoot(@"C:\Program Files", "an installed program's folder"),
            new ProtectedRoot(string.Empty, "a root this machine does not have"),
        },
        systemDriveRoot);

    [Theory]
    [InlineData(@"C:\Windows\System32\kernel32.dll")]
    [InlineData(@"C:\windows\system32\KERNEL32.DLL")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Windows\")]
    [InlineData(@"C:\Program Files\App\app.exe")]
    [InlineData(@"C:/Program Files/App/app.exe")]
    [InlineData(@"C:\Windows\..\Windows\System32\drivers\etc\hosts")]
    public void ReasonFor_ProtectsSystemLocations(string path)
    {
        Assert.NotNull(Paths().ReasonFor(path));
    }

    [Theory]
    [InlineData(@"D:\Projects\notes.txt")]
    [InlineData(@"C:\Users\Someone\Downloads\installer.msi")]
    [InlineData(@"C:\Windows.old\Users\Someone\old.txt")]
    [InlineData(@"C:\Program Files Backup\dump.zip")]
    public void ReasonFor_AllowsEverythingElse(string path)
    {
        Assert.Null(Paths().ReasonFor(path));
    }

    [Fact]
    public void ReasonFor_ProtectsFilesSittingInTheSystemDriveRoot_ButNotDeeperOnes()
    {
        var paths = Paths(systemDriveRoot: @"C:\");

        Assert.NotNull(paths.ReasonFor(@"C:\pagefile.sys"));
        Assert.Null(paths.ReasonFor(@"C:\Temp\scratch.tmp"));
        Assert.Null(paths.ReasonFor(@"D:\movie.mkv"));
    }

    [Fact]
    public void AFolderInTheSystemDriveRootIsStillWorthWalkingInto()
    {
        // The drive-root rule is about the files sitting in the root — pagefile.sys and the boot files.
        // From the path alone a folder in the root looks the same, so asking the deletion question about
        // C:\Users answers "the root of the system drive". Pruning a scan with that would throw away every
        // top-level folder of the system drive, which is most of the disk.
        var paths = Paths(systemDriveRoot: @"C:\");

        Assert.False(paths.Allows(@"C:\pagefile.sys"));
        Assert.True(paths.AllowsDirectoryContents(@"C:\Users"));
        Assert.True(paths.AllowsDirectoryContents(@"C:\Users\Someone\Documents"));

        // The fixed list still prunes, which is the whole point of walking with it.
        Assert.False(paths.AllowsDirectoryContents(@"C:\Windows"));
        Assert.False(paths.AllowsDirectoryContents(@"C:\Windows\System32"));
        Assert.False(paths.AllowsDirectoryContents(@"C:\Program Files\App"));
    }

    [Fact]
    public void ReasonFor_ProtectsFoldersWindowsManagesItself()
    {
        // Reaching into the bin would destroy the record the model's accuracy is measured against.
        Assert.NotNull(Paths().ReasonFor(@"D:\$Recycle.Bin\S-1-5-21\$RABCDEF.zip"));
        Assert.NotNull(Paths().ReasonFor(@"E:\System Volume Information\tracking.log"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\0invalid")]
    public void ReasonFor_RefusesPathsItCannotMakeSenseOf(string path)
    {
        Assert.NotNull(Paths().ReasonFor(path));
    }

    [Fact]
    public void ForThisMachine_ProtectsTheAppsOwnDataDirectory()
    {
        // The training answers and the model look exactly like what the rules recommend deleting: large,
        // stale, and never opened by anything the user would notice.
        var dataDirectory = Path.Combine(Path.GetTempPath(), "intellistorage-data");
        var paths = ProtectedPaths.ForThisMachine(dataDirectory);

        Assert.NotNull(paths.ReasonFor(Path.Combine(dataDirectory, "model.json")));
        Assert.Null(paths.ReasonFor(Path.Combine(Path.GetTempPath(), "intellistorage-data-elsewhere", "model.json")));
    }

    // ----- the folders programs keep their own data in -----

    private static ProtectedPaths WithAppData() => new(
        new[]
        {
            new ProtectedRoot(@"C:\Windows", "the Windows system folder"),
            new ProtectedRoot(@"C:\Users\Someone\AppData\Roaming", "a program's own settings", CacheExempt: true),
            new ProtectedRoot(@"C:\Users\Someone\AppData\Local", "a program's own data", CacheExempt: true),
        });

    [Theory]
    [InlineData(@"C:\Users\Someone\AppData\Roaming\SomeGame\savegame.sav")]
    [InlineData(@"C:\Users\Someone\AppData\Roaming\Vendor\licence.key")]
    [InlineData(@"C:\Users\Someone\AppData\Local\Vendor\settings.ini")]
    public void ASettingsOrSaveFileIsProtectedHoweverOldItIs(string path)
    {
        // These are exactly what the stale-file rule picks out: untouched for months, and the only copy
        // of something the user would miss immediately.
        Assert.NotNull(WithAppData().ReasonFor(path));
    }

    [Theory]
    [InlineData(@"C:\Users\Someone\AppData\Local\Temp\build-42.tmp")]
    [InlineData(@"C:\Users\Someone\AppData\Local\Vendor\Browser\Cache\f_00123")]
    [InlineData(@"C:\Users\Someone\AppData\Local\Vendor\Browser\Code Cache\js\index")]
    [InlineData(@"C:\Users\Someone\AppData\Roaming\Vendor\GPUCache\data_1")]
    public void ACacheFolderInsideThoseIsStillDeletable(string path)
    {
        // Without this exemption the tool would protect the browser caches, which are the biggest easy win
        // on a typical disk, and be left with nothing much to recommend.
        Assert.Null(WithAppData().ReasonFor(path));
    }

    [Fact]
    public void TheCacheExemptionDoesNotReachIntoTheSystemFolders()
    {
        // Program Files and Windows are coarse on purpose: a Cache folder in there is still not ours.
        Assert.NotNull(WithAppData().ReasonFor(@"C:\Windows\Temp\something.tmp"));
    }

    // ----- installations found anywhere on the machine -----

    /// <summary>Stands in for the on-disk probe: every path under the given directories is an installation.</summary>
    private sealed class FakeProgramDirectories : IProgramDirectoryProbe
    {
        private readonly string[] _directories;

        public FakeProgramDirectories(params string[] directories) => _directories = directories;

        public bool IsInsideProgramDirectory(string filePath) =>
            _directories.Any(d => filePath.StartsWith(d, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AProgramInstalledOutsideProgramFilesIsProtectedToo()
    {
        var paths = new ProtectedPaths(
            Array.Empty<ProtectedRoot>(),
            systemDriveRoot: null,
            programDirectories: new FakeProgramDirectories(@"D:\Steam\steamapps\common\Game"));

        Assert.Equal(
            "an installed program's folder",
            paths.ReasonFor(@"D:\Steam\steamapps\common\Game\data\sky.pak"));

        Assert.Null(paths.ReasonFor(@"D:\Films\holiday.mkv"));
    }

    [Fact]
    public void AProgramsOwnCacheIsStillDeletable()
    {
        var paths = new ProtectedPaths(
            Array.Empty<ProtectedRoot>(),
            systemDriveRoot: null,
            programDirectories: new FakeProgramDirectories(@"D:\Chat"));

        Assert.NotNull(paths.ReasonFor(@"D:\Chat\resources\app.asar"));
        Assert.Null(paths.ReasonFor(@"D:\Chat\Cache\f_000042"));
    }

    [Fact]
    public void ForThisMachine_ReportsItsOwnDataDirectoryAsItsOwn()
    {
        // The app's data directory normally sits under AppData, which is protected as well. The more
        // specific reason is the useful one, so it has to win.
        var dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IntelliStorage");

        if (string.IsNullOrEmpty(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)))
            return; // not Windows

        var paths = ProtectedPaths.ForThisMachine((IProgramDirectoryProbe?)null, dataDirectory);

        Assert.Equal("IntelliStorage's own data", paths.ReasonFor(Path.Combine(dataDirectory, "model.json")));
    }

    [Fact]
    public void ForThisMachine_ProtectsTheRealWindowsFolder()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrEmpty(windows))
            return; // not Windows, so the folders this is about do not exist

        Assert.NotNull(ProtectedPaths.ForThisMachine().ReasonFor(Path.Combine(windows, "explorer.exe")));
    }
}
