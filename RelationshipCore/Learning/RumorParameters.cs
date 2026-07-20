namespace RelationshipCore.Learning;

/// <summary>
/// Параметры распространения слухов: деградация уверенности за хоп и нижний порог доверия
/// к источнику (чтобы полный ноль доверия не блокировал слух навсегда).
/// </summary>
public sealed record RumorParameters
{
    /// <summary>Множитель certainty за каждый хоп передачи.</summary>
    public float HopDecay { get; init; } = 0.8f;

    /// <summary>Нижний порог доверия к источнику ∈ [0,1].</summary>
    public float TrustFloor { get; init; } = 0.1f;
}
