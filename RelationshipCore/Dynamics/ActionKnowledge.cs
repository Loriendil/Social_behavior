namespace RelationshipCore.Dynamics;

/// <summary>
/// Знание о совершённом действии — слух вида «agentId совершил actionId над patientId».
/// Реализует <see cref="IActionCarrying"/>: при принятии слуха оркестратор превращает знание
/// в <see cref="GameEvent"/> с dc = certainty слуха и прогоняет через обычный конвейер Perceive.
/// Это не <see cref="SocialRelation"/>: никакой динамики отношений тип не несёт,
/// только факт действия и структурное равенство по трём идентификаторам.
/// </summary>
public sealed class ActionKnowledge : IRelationship, IActionCarrying
{
    /// <summary>Кто совершил действие (агент события).</summary>
    public int AgentId { get; }

    /// <summary>Идентификатор действия из словаря игры.</summary>
    public int ActionId { get; }

    /// <summary>Над кем совершено действие (пациент события).</summary>
    public int PatientId { get; }

    public ActionKnowledge(int agentId, int actionId, int patientId)
    {
        AgentId = agentId;
        ActionId = actionId;
        PatientId = patientId;
    }

    /// <summary>
    /// Преобразует знание в событие модели Ochs ⟨agent, action, patient, dc⟩:
    /// dc передаётся извне (certainty слуха), время события задаётся оркестратором
    /// при вызове Perceive, поэтому <paramref name="time"/> здесь не используется.
    /// </summary>
    public GameEvent? ToEvent(float dc, float time) =>
        new GameEvent(AgentId, new ActionId(ActionId), PatientId, dc);

    /// <summary>Структурное равенство по тройке (AgentId, ActionId, PatientId).</summary>
    public bool Matches(IRelationship other) =>
        other is ActionKnowledge knowledge && Equals(knowledge);

    public override bool Equals(object? obj) =>
        obj is ActionKnowledge other &&
        other.AgentId == AgentId &&
        other.ActionId == ActionId &&
        other.PatientId == PatientId;

    public override int GetHashCode() =>
        HashCode.Combine(AgentId, ActionId, PatientId);
}
