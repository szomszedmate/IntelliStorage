namespace IntelliStorage.Core.Learning;

// Default locations for the app's data and settings, at the root of its drive.
public static class AiLocations
{
    public static string GetDefaultDataDirectory(string appBaseDirectory) =>
        Path.Combine(GetRoot(appBaseDirectory), "IntelliStorage", "ai-data");

    public static string GetSettingsFilePath(string appBaseDirectory) =>
        Path.Combine(GetRoot(appBaseDirectory), "IntelliStorage", "ai-settings.json");

    // Where the editable analysis thresholds live, next to the AI settings.
    public static string GetAnalysisSettingsFilePath(string appBaseDirectory) =>
        Path.Combine(GetRoot(appBaseDirectory), "IntelliStorage", "analysis-settings.json");

    private static string GetRoot(string appBaseDirectory)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(appBaseDirectory));
        return string.IsNullOrEmpty(root) ? appBaseDirectory : root;
    }
}
