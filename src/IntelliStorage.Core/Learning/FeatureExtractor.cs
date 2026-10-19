using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Learning;

/// <summary>
/// Turns <see cref="FileFacts"/> into the numeric vector the network consumes.
/// Deliberately small (~15 numbers, all scaled to roughly 0..1): with a single user's labels,
/// more features would mostly let the network memorize noise.
/// The Duplicate flag is intentionally not a feature in this version.
/// </summary>
public static class FeatureExtractor
{
    private const double MaxLog10Size = 12;
    private const double MaxDays = 730;
    private const int MaxDepth = 12;

    private static readonly IReadOnlyDictionary<string, FileTypeGroup> ExtensionGroups = BuildExtensionGroups();

    public static IReadOnlyList<string> FeatureNames { get; } = new[]
    {
        "log_size",
        "days_since_access",
        "days_since_write",
        "flag_temp",
        "flag_large",
        "flag_stale",
        "type_document",
        "type_image",
        "type_media",
        "type_archive",
        "type_executable",
        "type_temp_like",
        "type_other",
        "path_depth",
        "has_download_source",
    };

    public static int FeatureCount => FeatureNames.Count;

    /// <param name="referenceUtc">The moment "days since ..." is measured against (decision time when replaying a stored example).</param>
    public static float[] Extract(FileFacts facts, DateTime referenceUtc)
    {
        var features = new float[FeatureCount];

        features[0] = (float)Math.Min(Math.Log10(Math.Max(facts.SizeBytes, 0) + 1d) / MaxLog10Size, 1d);
        features[1] = ScaleDays(referenceUtc - facts.LastAccessTimeUtc);
        features[2] = ScaleDays(referenceUtc - facts.LastWriteTimeUtc);

        features[3] = facts.Categories.HasFlag(ScanCategory.Temp) ? 1f : 0f;
        features[4] = facts.Categories.HasFlag(ScanCategory.LargeFile) ? 1f : 0f;
        features[5] = facts.Categories.HasFlag(ScanCategory.StaleFile) ? 1f : 0f;

        features[6 + (int)GroupOf(facts.Extension)] = 1f;

        features[13] = (float)Math.Min(DirectoryDepth(facts.Path), MaxDepth) / MaxDepth;
        features[14] = facts.HasDownloadSource ? 1f : 0f;

        return features;
    }

    public static FileTypeGroup GroupOf(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return FileTypeGroup.Other;

        var normalized = extension.Trim().ToLowerInvariant();
        if (!normalized.StartsWith('.'))
            normalized = "." + normalized;

        return ExtensionGroups.TryGetValue(normalized, out var group) ? group : FileTypeGroup.Other;
    }

    private static float ScaleDays(TimeSpan age) =>
        (float)(Math.Min(Math.Max(age.TotalDays, 0), MaxDays) / MaxDays);

    private static int DirectoryDepth(string path)
    {
        var segments = path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        return Math.Max(segments.Length - 1, 0);
    }

    private static Dictionary<string, FileTypeGroup> BuildExtensionGroups()
    {
        var groups = new Dictionary<string, FileTypeGroup>();

        void Add(FileTypeGroup group, string extensions)
        {
            foreach (var extension in extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                groups[extension] = group;
        }

        Add(FileTypeGroup.Document, ".pdf .doc .docx .xls .xlsx .ppt .pptx .txt .rtf .odt .ods .odp .csv .md .epub");
        Add(FileTypeGroup.Image, ".jpg .jpeg .png .gif .bmp .webp .svg .tif .tiff .heic .psd .ico");
        Add(FileTypeGroup.Media, ".mp3 .wav .flac .ogg .m4a .aac .mp4 .mkv .avi .mov .wmv .webm .flv");
        Add(FileTypeGroup.Archive, ".zip .rar .7z .tar .gz .bz2 .xz .iso .img");
        Add(FileTypeGroup.Executable, ".exe .msi .dll .bat .cmd .apk .jar .msix");
        Add(FileTypeGroup.TempLike, ".tmp .temp .log .bak .old .cache .dmp .crdownload .part .partial");

        return groups;
    }
}
