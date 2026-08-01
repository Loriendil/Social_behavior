namespace RelationshipCore.Dynamics;

/// <summary>
/// Источник attitude воспринимающего к сущности. Для NPC значение выводится из Liking
/// социального отношения (статья, раздел III-A-2), для объектов и локаций — из Appraisal.
/// </summary>
public interface IAttitudeSource
{
    /// <summary>Возвращает attitude воспринимающего к целевой сущности ∈ [-1,1].</summary>
    float GetAttitude(int targetEntityId);
}
