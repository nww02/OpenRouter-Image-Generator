using System;
using System.Collections.Concurrent;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace Image_Generator.Converters;

/// <summary>
/// string path → cached Bitmap, for the stamp picker (the virtualizing list
/// realizes items on demand, and this decodes each stamp once, cached).
/// </summary>
public class StringToBitmapConverter : IValueConverter
{
    public static readonly StringToBitmapConverter Instance = new();

    private static readonly ConcurrentDictionary<string, Bitmap?> Cache = new();

    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        if (value is not string path)
            return null;
        return Cache.GetOrAdd(path, p =>
        {
            try
            {
                return new Bitmap(p);
            }
            catch
            {
                return null;
            }
        });
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}
