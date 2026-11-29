namespace RelationshipCore.Dynamics;

/// <summary>
/// Фильтр выражения эмоций (статья, III-B): персонаж может выражать не то, что
/// переживает. Типизированная форма (TASK_cleanup_pre_stageC_rev1.md, §2.3):
/// фильтр — объект, а не Func, чтобы состояние можно было сериализовать в снапшот.
/// Поддерживаются два встроенных семейства: <see cref="SuppressExpressionFilter"/> и
/// <see cref="MaskExpressionFilter"/>; создаются через фабрики
/// <see cref="ExpressionFilters.Suppress"/> / <see cref="ExpressionFilters.Mask"/>.
/// </summary>
public abstract class ExpressionFilter
{
    /// <summary>Применяет фильтр к вектору уже прошедших порог активации эмоций.</summary>
    public abstract EmotionVector Apply(EmotionVector emotions);
}

/// <summary>Скрывает перечисленные эмоции (обнуляет их интенсивность в выражении).</summary>
public sealed class SuppressExpressionFilter : ExpressionFilter
{
    public SuppressExpressionFilter(EmotionKind[] kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        foreach (var kind in kinds)
        {
            if (!Enum.IsDefined(kind))
            {
                throw new ArgumentOutOfRangeException(nameof(kinds), kind, "Неизвестный тип эмоции в фильтре suppress.");
            }
        }

        // Защитная копия: фильтр иммутабелен, внешняя мутация массива не влияет на него.
        _kinds = (EmotionKind[])kinds.Clone();
        _kindsView = Array.AsReadOnly(_kinds);
    }

    private readonly EmotionKind[] _kinds;
    private readonly IReadOnlyList<EmotionKind> _kindsView;

    /// <summary>Типы эмоций, скрываемые в выражении.</summary>
    public IReadOnlyList<EmotionKind> Kinds => _kindsView;

    public override EmotionVector Apply(EmotionVector emotions)
    {
        var result = emotions;
        foreach (var kind in _kinds)
        {
            result = result.With(kind, 0f);
        }

        return result;
    }
}

/// <summary>
/// Маскирует одну эмоцию под другую: скрывает <see cref="Hidden"/>, добавляя
/// <see cref="Shown"/> с заданной интенсивностью, если hidden была ненулевой.
/// </summary>
public sealed class MaskExpressionFilter : ExpressionFilter
{
    public MaskExpressionFilter(EmotionKind hidden, EmotionKind shown, float intensity)
    {
        if (!float.IsFinite(intensity))
        {
            throw new ArgumentOutOfRangeException(nameof(intensity), intensity, "Интенсивность маски должна быть конечным числом.");
        }

        if (!Enum.IsDefined(hidden))
        {
            throw new ArgumentOutOfRangeException(nameof(hidden), hidden, "Скрываемый тип эмоции вне EmotionKind.");
        }

        if (!Enum.IsDefined(shown))
        {
            throw new ArgumentOutOfRangeException(nameof(shown), shown, "Показываемый тип эмоции вне EmotionKind.");
        }

        Hidden = hidden;
        Shown = shown;
        // Политика диапазона едина с остальными типами-значениями: кламп конечных в [0,1].
        Intensity = Math.Clamp(intensity, 0f, 1f);
    }

    public EmotionKind Hidden { get; }

    public EmotionKind Shown { get; }

    public float Intensity { get; }

    public override EmotionVector Apply(EmotionVector emotions)
    {
        if (emotions[Hidden] <= 0f)
        {
            return emotions;
        }

        return emotions
            .With(Hidden, 0f)
            .With(Shown, Intensity);
    }
}

/// <summary>
/// Фабрики встроенных фильтров выражения эмоций (статья, III-B). См. классы-реализации
/// <see cref="SuppressExpressionFilter"/> и <see cref="MaskExpressionFilter"/>.
/// </summary>
public static class ExpressionFilters
{
    /// <summary>
    /// Скрывает перечисленные эмоции (обнуляет их интенсивность в выражении).
    /// </summary>
    public static ExpressionFilter Suppress(params EmotionKind[] kinds) =>
        new SuppressExpressionFilter(kinds);

    /// <summary>
    /// Маскирует одну эмоцию под другую: скрывает <paramref name="hidden"/>, добавляя
    /// <paramref name="shown"/> с заданной интенсивностью, если hidden была ненулевой.
    /// </summary>
    public static ExpressionFilter Mask(EmotionKind hidden, EmotionKind shown, float intensity) =>
        new MaskExpressionFilter(hidden, shown, intensity);
}
