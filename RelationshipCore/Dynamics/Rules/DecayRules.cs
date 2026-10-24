namespace RelationshipCore.Dynamics.Rules;

/// <summary>Экспоненциальное затухание эмоций во времени (раздел IV-A статьи Ochs: e(t) = e(t-1) * exp(-decayRate * dt)).</summary>
public static class DecayRules
{
    /// <summary>В статье decayRate = 0.1 для всех десяти эмоций.</summary>
    public const float DefaultDecayRate = 0.1f;

    public static EmotionVector Decay(EmotionVector emotions, float deltaTime, float decayRate = DefaultDecayRate)
    {
        // Нефинитные входы (NaN, ±∞) отклоняются явно: через exp() они превратили бы
        // в NaN весь вектор состояния (§5.2 TASK_implementation_state_integrity_rev1.md).
        if (!float.IsFinite(deltaTime))
        {
            throw new ArgumentOutOfRangeException(nameof(deltaTime), deltaTime, "Интервал затухания должен быть конечным числом.");
        }

        if (!float.IsFinite(decayRate))
        {
            throw new ArgumentOutOfRangeException(nameof(decayRate), decayRate, "Скорость затухания должна быть конечным числом.");
        }

        // Отрицательный deltaTime (события пришли не по порядку, время из прошлого) клампим в 0:
        // иначе exp(-rate × (−dt)) = exp(+...) > 1 и затухание превращается в усиление эмоций.
        // Движок (DecayToTime) и так не идёт назад, но метод публичный — контракт должен быть
        // безопасным для любого вызывающего.
        float clampedDt = Math.Max(deltaTime, 0f);
        float factor = MathF.Exp(-decayRate * clampedDt);
        var values = new float[EmotionVector.Count];

        for (int i = 0; i < EmotionVector.Count; i++)
        {
            values[i] = Math.Clamp(emotions[(EmotionKind)i] * factor, 0f, 1f);
        }

        return EmotionVector.FromBuffer(values);
    }

    /// <summary>
    /// При новом событии e(t) = max(триггер, затухшее старое значение) — новый стимул
    /// "перебивает" остаточную эмоцию только если он сильнее.
    /// </summary>
    public static EmotionVector Merge(EmotionVector decayedOld, EmotionVector trigger)
    {
        var values = new float[EmotionVector.Count];

        for (int i = 0; i < EmotionVector.Count; i++)
        {
            values[i] = MathF.Max(decayedOld[(EmotionKind)i], trigger[(EmotionKind)i]);
        }

        return EmotionVector.FromBuffer(values);
    }
}
