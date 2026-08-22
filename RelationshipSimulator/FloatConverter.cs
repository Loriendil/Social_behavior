using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RelationshipSimulator;

[ValueConversion(typeof(float), typeof(string))]
public sealed class FloatConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is float f ? f.ToString("F2", CultureInfo.InvariantCulture) : DependencyProperty.UnsetValue;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var str = (value as string)?.Replace(',', '.');
        return float.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
            ? f
            : DependencyProperty.UnsetValue;
    }
}