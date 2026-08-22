using System.Globalization;
using System.Windows;
using System.Windows.Data;
using RelationshipCore.Dynamics;

namespace RelationshipSimulator;

/// <summary>
/// Конвертер для отображения идентификатора агента события/слуха с учётом
/// специальных значений <see cref="GameEvent.NoAgent"/> и <see cref="GameEvent.UnknownAgent"/>.
/// </summary>
[ValueConversion(typeof(int), typeof(string))]
public sealed class AgentIdDisplayConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int id
            ? id switch
            {
                GameEvent.NoAgent => "Нет агента",
                GameEvent.UnknownAgent => "Неизвестно",
                _ => id.ToString(CultureInfo.InvariantCulture),
            }
            : DependencyProperty.UnsetValue;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        DependencyProperty.UnsetValue;
}
