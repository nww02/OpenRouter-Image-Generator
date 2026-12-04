using System;
using Avalonia.Data.Converters;
using Avalonia;

namespace Image_Generator.Converters;

/// <summary>
/// true → 3px border (active swatch highlight), false → 1px. Static instance
/// for x:Static use in XAML.
/// </summary>
public class BoolToThicknessConverter : IValueConverter
{
    public static readonly BoolToThicknessConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        var active = value is bool b && b;
        return new Thickness(active ? 3 : 1);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}
