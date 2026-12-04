using System.Globalization;
using System.Windows.Controls;

namespace RelationshipSimulator;

/// <summary>
/// Отклоняет значение вне [Min..Max] ДО того, как оно попадёт в модель.
/// NaN и бесконечности отклоняются всегда (§5.2 TASK_implementation_state_integrity_rev1.md):
/// double.TryParse принимает «NaN»/«Infinity», а Math.Clamp пропускает NaN дальше в состояние.
/// </summary>
public sealed class RangeValidationRule : ValidationRule
{
    public double Min { get; set; } = double.MinValue;
    public double Max { get; set; } = double.MaxValue;

    /// <summary>
    /// Разрешить пустой ввод (этап C, nullable-колонки «Заслуженность» и «Ожидаемая желат.
    /// для другого»): пустая ячейка — корректное значение null («нет переопределения»),
    /// а не ошибка «Ожидалось число». Для обычных float-колонок остаётся false — там
    /// пустой ввод по-прежнему отклоняется.
    /// </summary>
    public bool AllowEmpty { get; set; }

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
                return AllowEmpty
                    ? ValidationResult.ValidResult
                    : new ValidationResult(false, "Ожидалось число.");

            str = str.Replace(',', '.');
            if (!double.TryParse(str, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out number))
            {
                return new ValidationResult(false, "Ожидалось число (разделитель: точка или запятая).");
            }
        }

        // Нефинитные значения отклоняются до сравнения с диапазоном: NaN не проходит
        // ни одно сравнение, и без явной проверки попадал бы в модель.
        if (!double.IsFinite(number))
            return new ValidationResult(false, "Значение должно быть конечным числом (NaN и бесконечность недопустимы).");

        if (number < Min || number > Max)
            return new ValidationResult(false,
                $"Значение должно быть в диапазоне [{Min:0.##}..{Max:0.##}].");

        return ValidationResult.ValidResult;
    }
}