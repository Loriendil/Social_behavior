using System.Globalization;
using System.Windows;
using System.Windows.Data;
using RelationshipCore.Persistence;

namespace RelationshipSimulator;

/// <summary>Конвертер для локализованного отображения <see cref="StepKind"/> в UI.</summary>
[ValueConversion(typeof(StepKind), typeof(string))]
public sealed class StepKindConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is StepKind kind
            ? kind switch
            {
                StepKind.Event => "Событие",
                StepKind.Observation => "Наблюдение",
                StepKind.InformationTransfer => "Передача информации",
                StepKind.ObjectPerception => "Встреча с объектом",
                _ => value,
            }
            : DependencyProperty.UnsetValue;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s
            ? s switch
            {
                "Событие" => StepKind.Event,
                "Наблюдение" => StepKind.Observation,
                "Передача информации" => StepKind.InformationTransfer,
                "Встреча с объектом" => StepKind.ObjectPerception,
                _ => DependencyProperty.UnsetValue,
            }
            : DependencyProperty.UnsetValue;
}
