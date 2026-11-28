namespace IntelliStorage.Core.Learning;

/// <summary>
/// Default places for the app's own data and settings. They sit at the root of the drive the app runs from
/// (not in AppData, which is on the system drive, and not inside bin/obj, which gets cleaned),
/// e.g. app in S:\Projects\... gives S:\IntelliStorage\ai-data.
/// </summary>
public static class AiLocations
{
    public static string GetDefaultDataDirectory(string appBaseDirectory) =>
        Path.Combine(GetRoot(appBaseDirectory), "IntelliStorage", "ai-data");

    public static string GetSettingsFilePath(string appBaseDirectory) =>
        Path.Combine(GetRoot(appBaseDirectory), "IntelliStorage", "ai-settings.json");

    /// <summary>Where the editable analysis thresholds live, next to the AI settings.</summary>
    public static string GetAnalysisSettingsFilePath(string appBaseDirectory) =>
        Path.Combine(GetRoot(appBaseDirectory), "IntelliStorage", "analysis-settings.json");

    private static string GetRoot(string appBaseDirectory)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(appBaseDirectory));
        return string.IsNullOrEmpty(root) ? appBaseDirectory : root;
    }
}
