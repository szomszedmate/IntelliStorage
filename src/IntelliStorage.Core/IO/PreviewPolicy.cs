namespace IntelliStorage.Core.IO;

public sealed record PreviewDecision(bool IsAllowed, string? Reason);

/// <summary>Decides whether a file may be opened for a quick look from inside the app.</summary>
public static class PreviewPolicy
{
    public const long DefaultMaxBytes = 2L * 1024 * 1024 * 1024;

    // Programs and scripts must never be launched from a cleanup tool, even by accident.
    private static readonly HashSet<string> BlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msp", ".msix", ".appx", ".dll", ".sys", ".com", ".scr", ".cpl", ".jar", ".apk",
        ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".reg",
        ".lnk", ".inf", ".gadget",
    };

    public static bool IsBlockedExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return false;

        var normalized = extension.Trim();
        if (!normalized.StartsWith('.'))
            normalized = "." + normalized;

        return BlockedExtensions.Contains(normalized);
    }

    /// <remarks>Only reads metadata (FileInfo), so the file's access time is not touched.</remarks>
    public static PreviewDecision Evaluate(string path, long maxBytes = DefaultMaxBytes)
    {
        if (IsBlockedExtension(Path.GetExtension(path)))
            return new PreviewDecision(false, "Programs and scripts are never opened from here. Use \"Show in folder\" instead.");

        var info = new FileInfo(path);
        if (!info.Exists)
            return new PreviewDecision(false, "The file no longer exists.");

        if (info.Attributes.HasFlag(FileAttributes.Offline))
            return new PreviewDecision(false, "This file is only in the cloud (e.g. OneDrive). Opening it would download it.");

        if (info.Length > maxBytes)
        {
            var megabytes = maxBytes / (1024 * 1024);
            return new PreviewDecision(false, $"The file is larger than {megabytes} MB, copying it for a preview would take too long.");
        }

        return new PreviewDecision(true, null);
    }
}
