namespace IntelliStorage.Core.Analysis;

public sealed class AnalysisOptions
{
    public long LargeFileThresholdBytes { get; init; } = 500L * 1024 * 1024;

    public int StaleFileThresholdDays { get; init; } = 180;

    public IReadOnlyList<string> KnownTempPathFragments { get; init; } = new[]
    {
        Path.DirectorySeparatorChar + "Temp" + Path.DirectorySeparatorChar,
        Path.DirectorySeparatorChar + "tmp" + Path.DirectorySeparatorChar,
        Path.DirectorySeparatorChar + "AppData" + Path.DirectorySeparatorChar + "Local" + Path.DirectorySeparatorChar + "Temp" + Path.DirectorySeparatorChar,
        Path.DirectorySeparatorChar + "Cache" + Path.DirectorySeparatorChar,
        Path.DirectorySeparatorChar + "cache2" + Path.DirectorySeparatorChar,
        Path.DirectorySeparatorChar + "INetCache" + Path.DirectorySeparatorChar,
        Path.DirectorySeparatorChar + "CrashDumps" + Path.DirectorySeparatorChar,
    };
}
