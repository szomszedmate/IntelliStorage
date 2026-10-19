using IntelliStorage.Core.IO;

namespace IntelliStorage.Core.Tests;

public class PreviewTests
{
    private static readonly DateTime OldAccessTimeUtc = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly DateTime OldWriteTimeUtc = new(2019, 6, 7, 8, 9, 10, DateTimeKind.Utc);

    private static string MakeFile(DirectoryInfo dir, string name, string content = "hello preview", bool download = false)
    {
        var path = Path.Combine(dir.FullName, name);
        File.WriteAllText(path, content);
        if (download)
            File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.com/" + name + "\r\n");

        File.SetLastWriteTimeUtc(path, OldWriteTimeUtc);
        File.SetLastAccessTimeUtc(path, OldAccessTimeUtc);
        return path;
    }

    [Theory]
    [InlineData(".exe", true)]
    [InlineData("EXE", true)]
    [InlineData(".Bat", true)]
    [InlineData(".ps1", true)]
    [InlineData(".lnk", true)]
    [InlineData(".msi", true)]
    [InlineData(".pdf", false)]
    [InlineData(".jpg", false)]
    [InlineData(".zip", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsBlockedExtension_RecognizesProgramsAndScripts(string? extension, bool expected)
    {
        Assert.Equal(expected, PreviewPolicy.IsBlockedExtension(extension));
    }

    [Fact]
    public void Evaluate_AllowsAnOrdinaryFile_WithoutTouchingItsAccessTime()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-preview-test-");
        try
        {
            var path = MakeFile(dir, "doc.txt");

            var decision = PreviewPolicy.Evaluate(path);

            Assert.True(decision.IsAllowed);
            Assert.Null(decision.Reason);
            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(path));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Evaluate_RefusesProgramsEvenWhenTheFileExists()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-preview-test-");
        try
        {
            var decision = PreviewPolicy.Evaluate(MakeFile(dir, "setup.exe"));

            Assert.False(decision.IsAllowed);
            Assert.Contains("never opened", decision.Reason);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Evaluate_RefusesMissingFilesLargeFilesAndCloudOnlyFiles()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-preview-test-");
        try
        {
            Assert.False(PreviewPolicy.Evaluate(Path.Combine(dir.FullName, "nope.txt")).IsAllowed);

            var big = MakeFile(dir, "big.txt", new string('x', 5000));
            var tooBig = PreviewPolicy.Evaluate(big, maxBytes: 1000);
            Assert.False(tooBig.IsAllowed);
            Assert.Contains("larger", tooBig.Reason);

            var cloud = MakeFile(dir, "cloud.txt");
            File.SetAttributes(cloud, File.GetAttributes(cloud) | FileAttributes.Offline);
            var cloudDecision = PreviewPolicy.Evaluate(cloud);
            Assert.False(cloudDecision.IsAllowed);
            Assert.Contains("cloud", cloudDecision.Reason);
            File.SetAttributes(cloud, FileAttributes.Normal);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void CreateCopy_CopiesContentAndNameAndWriteTime_AndLeavesTheOriginalUntouched()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-preview-test-");
        var previews = Directory.CreateTempSubdirectory("intellistorage-preview-copies-");
        try
        {
            var original = MakeFile(root, "report.txt", "original content");

            var copy = new PreviewCopier(previews.FullName).CreateCopy(original);

            Assert.NotEqual(original, copy);
            Assert.Equal("report.txt", Path.GetFileName(copy));
            Assert.Equal(OldWriteTimeUtc, File.GetLastWriteTimeUtc(copy));

            // The point of the whole feature: the original's dates are exactly as before.
            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(original));
            Assert.Equal(OldWriteTimeUtc, File.GetLastWriteTimeUtc(original));

            Assert.Equal("original content", File.ReadAllText(copy));
        }
        finally
        {
            root.Delete(recursive: true);
            previews.Delete(recursive: true);
        }
    }

    [Fact]
    public void CreateCopy_KeepsTheDownloadedFromInternetMark()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-preview-test-");
        var previews = Directory.CreateTempSubdirectory("intellistorage-preview-copies-");
        try
        {
            var original = MakeFile(root, "invoice.docx", download: true);

            var copy = new PreviewCopier(previews.FullName).CreateCopy(original);

            Assert.Contains("HostUrl=https://example.com/invoice.docx", File.ReadAllText(copy + ":Zone.Identifier"));
            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(original));
        }
        finally
        {
            root.Delete(recursive: true);
            previews.Delete(recursive: true);
        }
    }

    [Fact]
    public void CreateCopy_WorksForFilesWithoutAnyDownloadMark()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-preview-test-");
        var previews = Directory.CreateTempSubdirectory("intellistorage-preview-copies-");
        try
        {
            var original = MakeFile(root, "plain.txt");

            var copy = new PreviewCopier(previews.FullName).CreateCopy(original);

            Assert.True(File.Exists(copy));
            Assert.False(File.Exists(copy + ":Zone.Identifier"));
        }
        finally
        {
            root.Delete(recursive: true);
            previews.Delete(recursive: true);
        }
    }

    [Fact]
    public void CreateCopy_GivesEveryCopyItsOwnFolder_SoSameNamedFilesDoNotCollide()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-preview-test-");
        var previews = Directory.CreateTempSubdirectory("intellistorage-preview-copies-");
        try
        {
            var original = MakeFile(root, "same.txt");
            var copier = new PreviewCopier(previews.FullName);

            var first = copier.CreateCopy(original);
            var second = copier.CreateCopy(original);

            Assert.NotEqual(first, second);
            Assert.True(File.Exists(first) && File.Exists(second));
        }
        finally
        {
            root.Delete(recursive: true);
            previews.Delete(recursive: true);
        }
    }

    [Fact]
    public void CleanUp_RemovesCopies_AndToleratesAMissingFolderAndOpenFiles()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-preview-test-");
        var previews = Directory.CreateTempSubdirectory("intellistorage-preview-copies-");
        try
        {
            var original = MakeFile(root, "a.txt");
            var copier = new PreviewCopier(previews.FullName);
            var closed = copier.CreateCopy(original);
            var held = copier.CreateCopy(original);

            using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                copier.CleanUp(); // must not throw although one copy is still open
                Assert.False(File.Exists(closed));
                Assert.True(File.Exists(held));
            }

            copier.CleanUp();
            Assert.False(File.Exists(held));

            new PreviewCopier(Path.Combine(previews.FullName, "missing")).CleanUp();
        }
        finally
        {
            root.Delete(recursive: true);
            previews.Delete(recursive: true);
        }
    }
}
