using System.Globalization;

namespace IntelliStorage.Core.Formatting;

public static class ByteSizeFormatter
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

    public static string Format(long bytes)
    {
        double size = bytes;
        var unitIndex = 0;

        while (size >= 1024 && unitIndex < Units.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }

        var formatted = unitIndex == 0
            ? size.ToString("0", CultureInfo.InvariantCulture)
            : size.ToString("0.##", CultureInfo.InvariantCulture);

        return $"{formatted} {Units[unitIndex]}";
    }
}
