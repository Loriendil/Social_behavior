using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RelationshipSimulator;

/// <summary>
/// Конвертер nullable-float для контекстных переопределений шага Event (этап C:
/// <c>EventRow.Deservingness</c> и <c>EventRow.PresumedDesirabilityForOther</c>).
/// Обычный <see cref="FloatConverter"/> здесь неприменим: модель строго различает
/// null (нет переопределения — авто-расчёт) и явный 0f (осознанный ноль), поэтому
/// пустая ячейка обязана превращаться в null, а введённый «0» — в 0f, и обратное
/// отображение тоже различимо (null → пусто, 0 → «0.00»).
/// Непарсимый ввод возвращает <see cref="DependencyProperty.UnsetValue"/> — источник
/// не обновляется; до конвертера such ввод отклоняет RangeValidationRule с AllowEmpty.
/// </summary>
[ValueConversion(typeof(float?), typeof(string))]
public sealed class NullableFloatConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is float f ? f.ToString("F2", CultureInfo.InvariantCulture) : string.Empty;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var str = (value as string)?.Trim().Replace(',', '.');
        if (string.IsNullOrEmpty(str))
        {
            return null; // пустая ячейка = «нет переопределения», а не ноль
        }

        return float.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
            ? f
            : DependencyProperty.UnsetValue;
    }
}
