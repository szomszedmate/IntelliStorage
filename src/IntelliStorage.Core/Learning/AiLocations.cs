namespace IntelliStorage.Core.Learning;

/// <summary>
/// Default places for AI data. They sit at the root of the drive the app runs from
/// (not in AppData, which is on the system drive, and not inside bin/obj, which gets cleaned),
/// e.g. app in S:\Projects\... gives S:\IntelliStorage\ai-data.
/// </summary>
public static class AiLocations
{
    public static string GetDefaultDataDirectory(string appBaseDirectory) =>
        Path.Combine(GetRoot(appBaseDirectory), "IntelliStorage", "ai-data");

    public static string GetSettingsFilePath(string appBaseDirectory) =>
        Path.Combine(GetRoot(appBaseDirectory), "IntelliStorage", "ai-settings.json");

    private static string GetRoot(string appBaseDirectory)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(appBaseDirectory));
        return string.IsNullOrEmpty(root) ? appBaseDirectory : root;
    }
}
