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

    public KnowledgeItem(int fromId, int toId, IRelationship relationship, float certainty, int sourceId, float time)
    {
        FromId = fromId;
        ToId = toId;
        Relationship = relationship;
        Certainty = ClampUnit(certainty);
        SourceId = sourceId;
        Time = time;
    }

    /// <summary>
    /// Создаёт копию для передачи слуха дальше: certainty уменьшается на коэффициент
    /// деградации хопа, источник заменяется на того, кто сейчас передаёт, а время
    /// фиксирует момент получения новым слушателем.
    /// </summary>
    public KnowledgeItem ForRelay(int newSourceId, float hopDecay, float time) =>
        new KnowledgeItem(FromId, ToId, Relationship, Certainty * hopDecay, newSourceId, time);

    private static float ClampUnit(float v) => Math.Clamp(v, 0f, 1f);
}
