namespace RelationshipCore.Dynamics;

/// <summary>
/// Статус события: отделяет «свершилось» от «ожидается» и от «ожидаемое не произошло».
/// Раньше эти три состояния кодировались одним числом <c>dc</c>, что приводило к ловушке:
/// <c>dc = 0</c> означал не «недостоверно», а «не случилось» (статья, III-A-3 и рис. 2).
/// </summary>
public enum EventStatus
{
    /// <summary>Событие свершилось (статья: dc = 1).</summary>
    Occurred,

    /// <summary>Событие ожидается с уверенностью Certainty ∈ (0,1).</summary>
    Prospective,

    /// <summary>Ожидавшееся событие не произошло (статья: dc = 0) → relief/disappointment.</summary>
    Disconfirmed,
}
