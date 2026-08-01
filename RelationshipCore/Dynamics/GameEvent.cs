namespace RelationshipCore.Dynamics;

/// <summary>
/// Событие: кортеж ⟨agent, action, patient, dc⟩ (раздел IV статьи Ochs).
/// dc ∈ [0,1] — степень уверенности воспринимающего (1 — очевидец, 0 — ожидаемое не произошло).
/// </summary>
public readonly struct GameEvent
{
    /// <summary>Действие не требует агента («Боб мёртв») — ∅ в статье, раздел III-A-3.</summary>
    public const int NoAgent = int.MinValue;

    /// <summary>Воспринимающий не знает, кто совершил действие («кто-то украл сокровище») — ⊥.</summary>
    public const int UnknownAgent = int.MinValue + 1;

    public GameEvent(int agentId, ActionId action, int patientId, float dc)
    {
        AgentId = agentId;
        Action = action;
        PatientId = patientId;
        Dc = Math.Clamp(dc, 0f, 1f);
    }

    public int AgentId { get; }

    public ActionId Action { get; }

    public int PatientId { get; }

    public float Dc { get; }

    /// <summary>
    /// <c>true</c>, если агент идентифицирован (не <see cref="NoAgent"/> и не <see cref="UnknownAgent"/>).
    /// </summary>
    public bool HasIdentifiedAgent => AgentId != NoAgent && AgentId != UnknownAgent;
}
