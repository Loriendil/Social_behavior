namespace RelationshipCore.Dynamics;

/// <summary>
/// Диапазон [Min, Max] для запросов к измерениям SocialRelation через SocialRelationPattern.
/// Ловушка (Hunyuan B4): <see cref="AtMost"/> строит [-1, max] — отрицательные значения
/// всегда входят, поэтому для измерений [0,1] (familiarity/solidarity) AtMost НЕ применять.
/// </summary>
public readonly struct FloatRange
{
    public FloatRange(float min, float max)
    {
        // Нефинитные границы (NaN, ±∞) отклоняются явно: NaN-сравнения всегда false,
        // поэтому min > max их бы пропустил молча (C10 аудита).
        if (!float.IsFinite(min))
        {
            throw new ArgumentOutOfRangeException(nameof(min), min, "Граница min должна быть конечным числом.");
        }

        if (!float.IsFinite(max))
        {
            throw new ArgumentOutOfRangeException(nameof(max), max, "Граница max должна быть конечным числом.");
        }

        if (min > max)
        {
            throw new ArgumentException($"Пустой диапазон: min={min} > max={max}.", nameof(min));
        }

        Min = min;
        Max = max;
    }

    public float Min { get; }

    public float Max { get; }

    public bool Contains(float value) => value >= Min && value <= Max;

    public static FloatRange AtLeast(float min) => new(min, 1f);

    public static FloatRange AtMost(float max) => new(-1f, max);
}
