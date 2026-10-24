namespace RelationshipCore.Learning;

/// <summary>
/// Ключ знания (TASK_implementation_state_integrity_rev1.md, §6): единое понятие идентичности
/// записи о знании, используемое хранилищем слухов движка, рёбрами графа (через
/// <see cref="IKnowledgeIdentity"/>), ретрансляцией, UI-поиском certainty и снапшотной
/// валидацией. Структурное равенство record struct'а даёт сравнение по значению.
/// </summary>
/// <param name="FromId">Источник отношения/знания (часть адресации ребра).</param>
/// <param name="ToId">Цель отношения/знания (часть адресации ребра).</param>
/// <param name="RelationshipType">Рантайм-тип отношения (WideEdge-слот).</param>
/// <param name="AgentId">Агент факта действия; 0 для типов без факта действия.</param>
/// <param name="ActionValue">Действие факта; 0 для типов без факта действия.</param>
/// <param name="PatientId">Пациент факта действия; 0 для типов без факта действия.</param>
public readonly record struct KnowledgeKey(
    int FromId,
    int ToId,
    Type RelationshipType,
    int AgentId,
    int ActionValue,
    int PatientId)
{
    /// <summary>
    /// Ключ знания для отношения на паре (fromId, toId): для ActionKnowledge включает тройку
    /// факта (агент, действие, пациент), для прочих типов — только тип (прежний WideEdge-слот).
    /// </summary>
    public static KnowledgeKey Of(int fromId, int toId, IRelationship relationship)
    {
        ArgumentNullException.ThrowIfNull(relationship);
        return relationship is RelationshipCore.Dynamics.ActionKnowledge action
            ? new KnowledgeKey(fromId, toId, relationship.GetType(), action.AgentId, action.ActionValue, action.PatientId)
            : new KnowledgeKey(fromId, toId, relationship.GetType(), 0, 0, 0);
    }
}
