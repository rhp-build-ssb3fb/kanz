using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Kanz.UI;

public sealed class TrConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Strings.Get(value as string, parameter as string ?? "");

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class FlowConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => (value as string) == "en" ? Avalonia.Media.FlowDirection.LeftToRight : Avalonia.Media.FlowDirection.RightToLeft;
    public object ConvertBack(object? value, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class DirConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => TextDirection.IsRtl(value as string) ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight;
    public object? ConvertBack(object? v, Type t, object? p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
}

public sealed class AlignConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => TextDirection.IsRtl(value as string) ? Avalonia.Media.TextAlignment.Right : Avalonia.Media.TextAlignment.Left;
    public object? ConvertBack(object? v, Type t, object? p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
}

public static class TextDirection
{
    /// <summary>True when the first strong character is right-to-left.</summary>
    public static bool IsRtl(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var ch in text)
        {
            if (ch >= '\u0590' && ch <= '\u08FF') return true;
            if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z')) return false;
        }
        return false;
    }
}

public sealed class BoolBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Brushes.Transparent : Brushes.Transparent;
    public object? ConvertBack(object? value, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}
