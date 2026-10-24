namespace RelationshipCore.Dynamics;

/// <summary>Личность NPC: пара черт (extraversion, neuroticism) ∈ [-1,1]² (раздел IV-A статьи Ochs).</summary>
public readonly struct Personality
{
    /// <summary>
    /// Конечные значения вне [-1,1] клампятся; нефинитные (NaN, ±∞) отклоняются
    /// ArgumentOutOfRangeException — NaN в состоянии недопустим (§5.2
    /// TASK_implementation_state_integrity_rev1.md).
    /// </summary>
    public Personality(float extraversion, float neuroticism)
    {
        if (!float.IsFinite(extraversion))
        {
            throw new ArgumentOutOfRangeException(nameof(extraversion), extraversion, "Экстраверсия должна быть конечным числом.");
        }

        if (!float.IsFinite(neuroticism))
        {
            throw new ArgumentOutOfRangeException(nameof(neuroticism), neuroticism, "Нейротизм должен быть конечным числом.");
        }

        Extraversion = Math.Clamp(extraversion, -1f, 1f);
        Neuroticism = Math.Clamp(neuroticism, -1f, 1f);
    }

    public float Extraversion { get; }

    public float Neuroticism { get; }

    public static readonly Personality Neutral = new(0f, 0f);
}
