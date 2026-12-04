using System;
using Avalonia.Data.Converters;

namespace Image_Generator.Converters;

/// <summary>
/// null → false, anything → true. Static instance for x:Static use in XAML;
/// used to show controls only when a focused object exists.
/// </summary>
public class NullToBoolConverter : IValueConverter
{
    public static readonly NullToBoolConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => value is not null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}
