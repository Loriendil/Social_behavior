using System.Globalization;
using System.Windows.Controls;

namespace RelationshipSimulator;

/// <summary>
/// Отклоняет значение вне [Min..Max] ДО того, как оно попадёт в модель.
/// </summary>
public sealed class RangeValidationRule : ValidationRule
{
    public double Min { get; set; } = double.MinValue;
    public double Max { get; set; } = double.MaxValue;

    public override ValidationResult Validate(object value, CultureInfo cultureInfo)
    {
        double number;

        // Если значение уже число (прошло через конвертер) — используем напрямую
        if (value is double d) number = d;
        else if (value is float f) number = f;
        else if (value is int i) number = i;
        else
        {
            // Если строка — парсим с учётом обоих разделителей
            var str = value as string;
            if (string.IsNullOrWhiteSpace(str))
                return new ValidationResult(false, "Ожидалось число.");

            str = str.Replace(',', '.');
            if (!double.TryParse(str, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out number))
            {
                return new ValidationResult(false, "Ожидалось число (разделитель: точка или запятая).");
            }
        }

        if (number < Min || number > Max)
            return new ValidationResult(false,
                $"Значение должно быть в диапазоне [{Min:0.##}..{Max:0.##}].");

        return ValidationResult.ValidResult;
    }
}