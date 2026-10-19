namespace IntelliStorage.Core.Learning;

/// <summary>
/// Coarse file-type buckets. One-hot encoding every extension would explode the feature count,
/// which is harmful with only a few dozen labeled examples.
/// The order of the members is the order of the type_* features.
/// </summary>
public enum FileTypeGroup
{
    Document,
    Image,
    Media,
    Archive,
    Executable,
    TempLike,
    Other,
}
