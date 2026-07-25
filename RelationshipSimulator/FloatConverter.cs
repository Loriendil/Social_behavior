using System;
using System.Globalization;
using System.Windows.Data;

namespace RelationshipSimulator;

public class FloatConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is float f ? f.ToString("F2", CultureInfo.InvariantCulture) : "0.00";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var str = (value as string)?.Replace(',', '.');
        return float.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
            ? f
            : 0f;
    }
}