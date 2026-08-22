using System.Collections;
using System.Globalization;
using Avalonia.Data.Converters;
using IntelliStorage.App.ViewModels;

namespace IntelliStorage.App.Converters;

public sealed class IsRowMarkedConverter : IMultiValueConverter
{
    public static readonly IsRowMarkedConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 2 || values[0] is not RecommendationRow row || values[1] is not IEnumerable selectedRows)
            return false;

        foreach (var selectedRow in selectedRows)
        {
            if (Equals(selectedRow, row))
                return true;
        }

        return false;
    }
}
