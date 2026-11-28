using IntelliStorage.Core.Safety;

namespace IntelliStorage.Core.Tests;

public class ProgramDirectoryProbeTests
{
    /// <summary>A pretend disk: directory to the file names in it. Keys have no trailing separator.</summary>
    private static ProgramDirectoryProbe Probe(
        Dictionary<string, string[]> disk,
        int ancestorDepth = ProgramDirectoryProbe.DefaultAncestorDepth,
        IEnumerable<string>? neverProgramDirectories = null)
    {
        return new ProgramDirectoryProbe(
            ancestorDepth,
            dir => disk.TryGetValue(dir, out var files) ? files : Array.Empty<string>(),
            neverProgramDirectories ?? Array.Empty<string>());
    }

    [Fact]
    public void ALibraryNextToTheFileMarksAnInstallation()
    {
        var probe = Probe(new() { [@"D:\Tools\Converter"] = new[] { "convert.exe", "codec.dll" } });

        Assert.True(probe.IsInsideProgramDirectory(@"D:\Tools\Converter\presets.dat"));
    }

    [Fact]
    public void ALibraryAboveTheFileMarksAnInstallation()
    {
        // A game's assets sit below the executable, which is the case the fixed path list misses entirely.
        var probe = Probe(new() { [@"D:\Steam\steamapps\common\Game"] = new[] { "Game.exe", "engine.dll" } });

        Assert.True(probe.IsInsideProgramDirectory(@"D:\Steam\steamapps\common\Game\data\textures\sky.pak"));
    }

    [Fact]
    public void TheWalkUpwardsStopsAtTheConfiguredDepth()
    {
        var probe = Probe(
            new() { [@"D:\App"] = new[] { "core.dll" } },
            ancestorDepth: 1);

        Assert.True(probe.IsInsideProgramDirectory(@"D:\App\bin\thing.dat"));
        Assert.False(probe.IsInsideProgramDirectory(@"D:\App\a\b\c\thing.dat"));
    }

    [Fact]
    public void AnExecutableOnItsOwnIsNotAnInstallation()
    {
        // Otherwise a Downloads folder with one installer in it would become undeletable, which would take
        // away the single most useful thing the app does.
        var probe = Probe(new() { [@"C:\Users\Someone\Downloads"] = new[] { "setup.exe", "holiday.jpg" } });

        Assert.False(probe.IsInsideProgramDirectory(@"C:\Users\Someone\Downloads\holiday.jpg"));
    }

    [Fact]
    public void AStrayLibraryInADriveRootDoesNotProtectTheWholeDrive()
    {
        var probe = Probe(new() { ["D:"] = new[] { "leftover.dll" } });

        Assert.False(probe.IsInsideProgramDirectory(@"D:\movie.mkv"));
    }

    [Fact]
    public void TheUsersOwnFoldersAreNeverTreatedAsInstallations()
    {
        var disk = new Dictionary<string, string[]>
        {
            [@"C:\Users\Someone\Documents"] = new[] { "stray.dll", "thesis.docx" },
            [@"C:\Users\Someone\Documents\PortableApp"] = new[] { "app.exe", "app.dll" },
        };

        var probe = Probe(disk, neverProgramDirectories: new[] { @"C:\Users\Someone\Documents" });

        // The folder itself is spared the heuristic...
        Assert.False(probe.IsInsideProgramDirectory(@"C:\Users\Someone\Documents\thesis.docx"));

        // ...but a program unpacked inside it is still a program.
        Assert.True(probe.IsInsideProgramDirectory(@"C:\Users\Someone\Documents\PortableApp\settings.ini"));
    }

    [Fact]
    public void ADirectoryIsProbedOnceHoweverManyFilesAreAskedAbout()
    {
        // A scan asks about tens of thousands of files, nearly all of them sharing a few hundred
        // directories. Without the cache this would be one directory listing per file.
        var listings = 0;
        var probe = new ProgramDirectoryProbe(
            ancestorDepth: 0,
            listFileNames: _ =>
            {
                listings++;
                return new[] { "core.dll" };
            },
            neverProgramDirectories: Array.Empty<string>());

        Assert.True(probe.IsInsideProgramDirectory(@"D:\App\one.dat"));
        Assert.True(probe.IsInsideProgramDirectory(@"D:\App\two.dat"));
        Assert.True(probe.IsInsideProgramDirectory(@"D:\App\three.dat"));

        Assert.Equal(1, listings);
    }

    [Fact]
    public void AnUnreadableDirectoryIsNotEvidenceEitherWay()
    {
        // This runs inside the analysis of every scanned file, so a folder the user cannot list must not
        // take the scan down with it.
        var probe = new ProgramDirectoryProbe(
            ancestorDepth: 0,
            listFileNames: _ => throw new UnauthorizedAccessException(),
            neverProgramDirectories: Array.Empty<string>());

        Assert.False(probe.IsInsideProgramDirectory(@"D:\App\one.dat"));
    }
}
