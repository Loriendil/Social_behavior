namespace RelationshipCore.Dynamics;

/// <summary>
/// Пороги активации и насыщения эмоций. Ниже порога активации эмоция не влияет на поведение;
/// выше порога насыщения — отключает рациональное принятие решений (см. общее описание модели Ochs).
/// Порог активации 0.2 — по статье Ochs, раздел III-C-3 [П]: OCC-2e вводит порог как
/// психологический конструкт (глава 9: emotion potential против emotion threshold), но числовых
/// значений не даёт, поэтому число проектное со ссылкой на Ochs. Порог насыщения статья
/// не фиксирует — настраиваемый параметр игры.
/// </summary>
public sealed class EmotionThresholds
{
    /// <summary>
    /// Конечные значения вне [0,1] клампятся; нефинитные (NaN, ±∞) отклоняются
    /// ArgumentOutOfRangeException (§5.2 TASK_implementation_state_integrity_rev1.md).
    /// </summary>
    public EmotionThresholds(float activation = 0.2f, float saturation = 0.9f)
    {
        if (!float.IsFinite(activation))
        {
            throw new ArgumentOutOfRangeException(nameof(activation), activation, "Порог активации должен быть конечным числом.");
        }

        if (!float.IsFinite(saturation))
        {
            throw new ArgumentOutOfRangeException(nameof(saturation), saturation, "Порог насыщения должен быть конечным числом.");
        }

        Activation = Math.Clamp(activation, 0f, 1f);
        Saturation = Math.Clamp(saturation, 0f, 1f);
    }

    public float Activation { get; }

    public float Saturation { get; }

    /// <summary>
    /// Задел (ADR-013, п. 7): порог возникновения по типу эмоции и личности. Реализация не
    /// требуется — порог остаётся одной константой <see cref="Activation"/> на все типы (0.2,
    /// Ochs III-C-3 [П]). Модуляция порога личностью и настроением — этап E; тогда эта
    /// сигнатура станет местом, где личность и настроение входят в гейт возникновения.
    /// </summary>
    public float ActivationThreshold(EmotionKind kind, Personality personality) => Activation;

    public bool IsActive(EmotionVector emotions, EmotionKind kind) => emotions[kind] >= Activation;

    public bool IsSaturated(EmotionVector emotions, EmotionKind kind) => emotions[kind] >= Saturation;
}
