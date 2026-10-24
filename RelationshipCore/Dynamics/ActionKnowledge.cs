namespace RelationshipCore.Dynamics;

/// <summary>
/// Знание о совершённом действии — слух вида «agentId совершил actionId над patientId».
/// Реализует <see cref="IActionCarrying"/>: при принятии слуха оркестратор превращает знание
/// в <see cref="GameEvent"/> со статусом Occurred и уверенностью слуха (R4-C4: действие уже
/// совершено, поэтому это joy/distress, ослабленные неуверенностью, а не hope/fear)
/// и прогоняет через обычный конвейер Perceive.
/// Это не <see cref="SocialRelation"/>: никакой динамики отношений тип не несёт,
/// только факт действия и структурное равенство по трём идентификаторам.
/// </summary>
public sealed class ActionKnowledge : IRelationship, IActionCarrying, IKnowledgeIdentity
{
    /// <summary>Кто совершил действие (агент события).</summary>
    public int AgentId { get; }

    /// <summary>
    /// Числовое значение идентификатора действия из словаря игры. Имя свойства — ActionValue,
    /// не ActionId, чтобы не затенять тип <see cref="ActionId"/> (E4-K9); конструктор по-прежнему
    /// принимает int. JSON-ключ остаётся "actionId" для обратной совместимости (см. ActionKnowledgeSerializer).
    /// </summary>
    public int ActionValue { get; }

    /// <summary>Над кем совершено действие (пациент события).</summary>
    public int PatientId { get; }

    public ActionKnowledge(int agentId, int actionId, int patientId)
    {
        AgentId = agentId;
        ActionValue = actionId;
        PatientId = patientId;
    }

    /// <summary>
    /// Преобразует знание в событие модели Ochs ⟨agent, action, patient, Occurred, certainty⟩.
    /// Знание описывает совершённое действие, поэтому статус всегда Occurred, а certainty
    /// слуха передаётся извне и масштабирует интенсивность эмоций. Момент симуляции не входит
    /// в событие — время задаётся вызывающей стороной при Perceive(perceiverId, evt, time) (E4-K10).
    /// </summary>
    public GameEvent? ToEvent(float certainty) =>
        new GameEvent(AgentId, new ActionId(ActionValue), PatientId, EventStatus.Occurred, certainty);

    /// <summary>Структурное равенство по тройке (AgentId, ActionValue, PatientId).</summary>
    public bool Matches(IRelationship other) =>
        other is ActionKnowledge knowledge && Equals(knowledge);

    /// <summary>
    /// Ключ знания (TASK_implementation_state_integrity_rev1.md, §6): знание о действии
    /// идентично другому, только если совпадают все три идентификатора факта. Два разных
    /// действия одной пары агент–пациент — разные знания и сосуществуют в графе.
    /// </summary>
    public bool SameKnowledge(IRelationship other) =>
        other is ActionKnowledge knowledge && Equals(knowledge);

    public override bool Equals(object? obj) =>
        obj is ActionKnowledge other &&
        other.AgentId == AgentId &&
        other.ActionValue == ActionValue &&
        other.PatientId == PatientId;

    public override int GetHashCode() =>
        HashCode.Combine(AgentId, ActionValue, PatientId);
}
