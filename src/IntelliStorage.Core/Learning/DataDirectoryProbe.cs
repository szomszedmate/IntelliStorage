namespace IntelliStorage.Core.Learning;

public sealed record ProbeResult(bool IsWritable, string? Error);

/// <summary>
/// Checks that a directory can really be written to (a full or read-only drive fails here,
/// not silently later when the first label is saved).
/// </summary>
public static class DataDirectoryProbe
{
    public static ProbeResult Check(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return new ProbeResult(false, "No directory is set.");

        try
        {
            Directory.CreateDirectory(directory);

            var probeFile = Path.Combine(directory, ".write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probeFile, "ok");
            File.Delete(probeFile);

            return new ProbeResult(true, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new ProbeResult(false, ex.Message);
        }
    }
}
