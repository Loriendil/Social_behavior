using System.Globalization;
using System.Windows;
using System.Windows.Data;
using RelationshipCore.Dynamics;

namespace RelationshipSimulator;

/// <summary>Конвертер для локализованного отображения <see cref="EventStatus"/> в UI.</summary>
[ValueConversion(typeof(EventStatus), typeof(string))]
public sealed class EventStatusConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is EventStatus status
            ? status switch
            {
                EventStatus.Occurred => "Свершилось",
                EventStatus.Prospective => "Ожидается",
                EventStatus.Disconfirmed => "Не произошло",
                _ => value,
            }
            : DependencyProperty.UnsetValue;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s
            ? s switch
            {
                "Свершилось" => EventStatus.Occurred,
                "Ожидается" => EventStatus.Prospective,
                "Не произошло" => EventStatus.Disconfirmed,
                _ => DependencyProperty.UnsetValue,
            }
            : DependencyProperty.UnsetValue;
}
