namespace RelationshipCore.Learning;

/// <summary>
/// Параметры распространения слухов: деградация уверенности за хоп и нижний порог доверия
/// к источнику (чтобы полный ноль доверия не блокировал слух навсегда).
/// Оба значения клампятся в [0,1] в init-аксессорах (E4-K12) — иначе HopDecay>1 усиливал бы
/// слух при передаче, а TrustFloor>1 блокировал бы принятие навсегда.
/// </summary>
public sealed record RumorParameters
{
    /// <summary>Множитель certainty за каждый хоп передачи. Клампится в [0,1]; нефинитное значение отклоняется ArgumentOutOfRangeException (§5.2).</summary>
    public float HopDecay
    {
        get => _hopDecay;
        init => _hopDecay = ClampUnitFinite(value);
    }

    /// <summary>Нижний порог доверия к источнику ∈ [0,1]. Клампится в [0,1]; нефинитное значение отклоняется ArgumentOutOfRangeException (§5.2).</summary>
    public float TrustFloor
    {
        get => _trustFloor;
        init => _trustFloor = ClampUnitFinite(value);
    }

    private static float ClampUnitFinite(float v)
    {
        if (!float.IsFinite(v))
        {
            throw new ArgumentOutOfRangeException(nameof(v), v, "Параметр слухов должен быть конечным числом (NaN и ±∞ недопустимы).");
        }

        return Math.Clamp(v, 0f, 1f);
    }

    private float _hopDecay = 0.8f;
    private float _trustFloor = 0.1f;
}
