namespace RelationshipCore.Learning;

/// <summary>
/// Знание узла об отношении чужой пары (или своей) с метаданными слуха: certainty
/// (уверенность/степень деградации при передаче), источник сообщения и момент получения.
/// </summary>
public sealed class KnowledgeItem
{
    /// <summary>Источник отношения (о ком отношение).</summary>
    public int FromId { get; }

    /// <summary>Цель отношения.</summary>
    public int ToId { get; }

    /// <summary>Само отношение, о котором идёт речь в слухе.</summary>
    public IRelationship Relationship { get; }

    /// <summary>Уверенность в слухе ∈ [0,1]. Очевидец события имеет 1.0.</summary>
    public float Certainty { get; }

    /// <summary>Кто сообщил слух; равен <see cref="FromId"/>, если узел — очевидец.</summary>
    public int SourceId { get; }

    /// <summary>Момент получения знания.</summary>
    public float Time { get; }

    /// <summary>
    /// Создаёт знание. Конечные вне диапазона значения <paramref name="certainty"/> клампятся
    /// в [0,1]; нефинитные (NaN, ±∞) отклоняются ArgumentOutOfRangeException — молчаливая
    /// подмена NaN запрещена (TASK_implementation_state_integrity_rev1.md, §5.2).
    /// Для <see cref="RelationshipCore.Dynamics.ActionKnowledge"/> координаты обязаны быть
    /// согласованы с фактом: FromId == AgentId, ToId == PatientId — иначе знание противоречиво
    /// (адресация ребра расходится с содержимым факта).
    /// </summary>
    public KnowledgeItem(int fromId, int toId, IRelationship relationship, float certainty, int sourceId, float time)
    {
        ArgumentNullException.ThrowIfNull(relationship);
        if (!float.IsFinite(certainty))
        {
            throw new ArgumentOutOfRangeException(nameof(certainty), certainty, "Уверенность должна быть конечным числом.");
        }

        if (!float.IsFinite(time))
        {
            throw new ArgumentOutOfRangeException(nameof(time), time, "Время должно быть конечным числом.");
        }

        if (relationship is RelationshipCore.Dynamics.ActionKnowledge action &&
            (action.AgentId != fromId || action.PatientId != toId))
        {
            throw new ArgumentException(
                $"Координаты знания о действии противоречат факту: FromId={fromId}/ToId={toId}, " +
                $"но ActionKnowledge(agent={action.AgentId}, patient={action.PatientId}).",
                nameof(relationship));
        }

        FromId = fromId;
        ToId = toId;
        Relationship = relationship;
        Certainty = ClampUnit(certainty);
        SourceId = sourceId;
        Time = time;
    }

    /// <summary>
    /// Ключ знания (§6 TASK_implementation_state_integrity_rev1.md): то, по чему запись
    /// идентифицируется в хранилище слухов, на ребре графа и в снапшотной валидации.
    /// Для <see cref="RelationshipCore.Dynamics.ActionKnowledge"/> ключ включает тройку факта
    /// (агент, действие, пациент) — два разных действия одной пары не сливаются. Для прочих
    /// типов ключ — (FromId, ToId, рантайм-тип): прежняя замена версии знания о той же паре
    /// и типе сохраняется. SourceId, Certainty и Time в ключ не входят: более достоверная
    /// версия того же факта заменяет менее достоверную по правилу доверия.
    /// </summary>
    public KnowledgeKey GetKey() => KnowledgeKey.Of(FromId, ToId, Relationship);

    /// <summary>
    /// Создаёт копию для передачи слуха дальше: certainty уменьшается на коэффициент
    /// деградации хопа, источник заменяется на того, кто сейчас передаёт, а время
    /// фиксирует момент получения новым слушателем.
    /// </summary>
    public KnowledgeItem ForRelay(int newSourceId, float hopDecay, float time) =>
        new KnowledgeItem(FromId, ToId, Relationship, Certainty * hopDecay, newSourceId, time);

    private static float ClampUnit(float v) => Math.Clamp(v, 0f, 1f);
}
