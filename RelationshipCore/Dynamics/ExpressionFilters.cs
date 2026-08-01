namespace RelationshipCore.Dynamics;

/// <summary>
/// Готовые фильтры выражения эмоций (статья, III-B): персонаж может выражать не то, что
/// переживает. Каждый фильтр принимает вектор уже прошедших порог активации эмоций и
/// возвращает вектор выражаемых эмоций.
/// </summary>
public static class ExpressionFilters
{
    /// <summary>
    /// Скрывает перечисленные эмоции (обнуляет их интенсивность в выражении).
    /// </summary>
    public static Func<EmotionVector, EmotionVector> Suppress(params EmotionKind[] kinds)
    {
        return vector =>
        {
            var result = vector;
            foreach (var kind in kinds)
            {
                result = result.With(kind, 0f);
            }

            return result;
        };
    }

    /// <summary>
    /// Маскирует одну эмоцию под другую: скрывает <paramref name="hidden"/>, добавляя
    /// <paramref name="shown"/> с заданной интенсивностью, если hidden была ненулевой.
    /// </summary>
    public static Func<EmotionVector, EmotionVector> Mask(EmotionKind hidden, EmotionKind shown, float intensity)
    {
        return vector =>
        {
            if (vector[hidden] <= 0f)
            {
                return vector;
            }

            return vector
                .With(hidden, 0f)
                .With(shown, intensity);
        };
    }
}
