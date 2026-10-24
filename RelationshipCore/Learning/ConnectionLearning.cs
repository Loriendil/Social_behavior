using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;

namespace RelationshipCore.Learning;

/// <summary>
/// Простое обучение новым отношениям через полученные Connection (дисс. О'Коннора, разделы 3.4.3 и
/// 4.4.2, рис. 3.4): получатель сравнивает присланное ребро (from, to, relationship) со своим уже
/// известным знанием о той же паре (которое может быть косвенным — предположением о чужих
/// отношениях) и либо принимает его, либо отвергает.
///
/// Правило принятия — по весу (дисс., раздел 4.4.2, "Relationship Evaluation"/"Adopting new
/// Relationships"): если знания о паре ещё нет — присланное принимается как есть (в прототипе
/// автора это тоже сделано "для простоты"); если знание уже есть и конфликтует — остаётся то,
/// у которого больше вес. Что такое "вес" — не часть модели графа (IRelationship нарочно ничего
/// не знает о своём "весе"), поэтому вызывающая сторона передаёт функцию извлечения веса явно.
/// </summary>
public static class ConnectionLearning
{
    /// <summary>
    /// Оценивает присланное ребро received с точки зрения learner. Если у learner ещё нет
    /// знания о паре (received.From, received.To), либо есть, но с меньшим весом, чем у
    /// received, — создаёт в графе от имени learner НОВОЕ ребро (прямое, если learner —
    /// сам received.From, иначе косвенное — предположение о чужих отношениях) и возвращает true.
    /// Иначе оставляет существующее знание нетронутым и возвращает false.
    /// Сам экземпляр отношения received.Relationship разделяется по ссылке между отправителем
    /// и получателем — копирование не выполняется; независимость знания обеспечивается
    /// неизменяемостью реализаций <see cref="IRelationship"/> (Г7).
    /// </summary>
    public static bool Learn(DeepGraph graph, INode learner, IEdge received, Func<IRelationship, float> weight)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(learner);
        ArgumentNullException.ThrowIfNull(received);
        ArgumentNullException.ThrowIfNull(weight);
        var existing = graph.GetNodeEdge(learner, received.From, received.To, received.Relationship);

        if (existing is not null && weight(existing.Relationship) >= weight(received.Relationship))
        {
            return false;
        }

        graph.AddEdge(learner, new Edge(received.From, received.To, received.Relationship));
        return true;
    }

    /// <summary>Удобная перегрузка — принимает уже упакованное в ConnectionMessage ребро.</summary>
    public static bool Learn(DeepGraph graph, INode learner, ConnectionMessage message, Func<IRelationship, float> weight)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(learner);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(weight);
        return Learn(graph, learner, message.Connection, weight);
    }

    /// <summary>
    /// Оценивает присланное знание <paramref name="item"/> с точки зрения learner с учётом
    /// доверия к источнику (дисс., §4.4.2, §6.2.1): доверие выводится из отношения
    /// learner → source через функцию <paramref name="trustOf"/>, присланный вес умножается
    /// на доверие и на уверенность слуха, и только если он превышает вес существующего знания —
    /// слух принимается и записывается ребром в граф от имени learner (прямое, если
    /// learner == from, иначе косвенное).
    /// </summary>
    /// <param name="existingStrength">
    /// Сила существующего знания (weight × trust × certainty) — передаётся, если запись
    /// о слухе есть. <c>null</c> означает «записи о слухе нет»: если ребро при этом
    /// существует, оно попало в граф минуя слухи (прямой Learn, AddEdge из прикладного кода,
    /// ручная правка снапшота) и метаданных о его происхождении нет — тогда за силу берётся
    /// <c>weight(existing) × TrustFloor × 1.0</c> (слух с нейтральными метаданными), а не
    /// сырой вес. Иначе ребро ActionKnowledge, чей вес — константа 1f, было бы неперебиваемо
    /// никаким слухом: присланный вес 1 × trust × certainty строго меньше 1 при любом
    /// реалистичном доверии (R4-C5).
    /// </param>
    public static bool LearnWithTrust(
        DeepGraph graph, INode learner, KnowledgeItem item,
        Func<IRelationship, float> weight,
        Func<IRelationship, float> trustOf,
        RumorParameters parameters,
        float? existingStrength = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(learner);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(weight);
        ArgumentNullException.ThrowIfNull(trustOf);
        ArgumentNullException.ThrowIfNull(parameters);
        var source = graph.GetNode(item.SourceId)
            ?? throw new InvalidOperationException($"Узел-источник слуха {item.SourceId} отсутствует в графе.");
        var from = graph.GetNode(item.FromId)
            ?? throw new InvalidOperationException($"Узел-источник отношения {item.FromId} отсутствует в графе.");
        var to = graph.GetNode(item.ToId)
            ?? throw new InvalidOperationException($"Узел-цель отношения {item.ToId} отсутствует в графе.");

        float trust = ComputeTrust(graph, learner, source, trustOf, parameters.TrustFloor);

        // Существующее знание ищется по ключу знания (тип + идентичность содержимого,
        // IKnowledgeIdentity): слух о ДРУГОМ действии той же пары — другое знание и не
        // конфликтует с уже хранящимся (ключ знания, §6 TASK_implementation_state_integrity_rev1.md).
        var existing = graph.GetNodeEdge(learner, from, to, item.Relationship);
        float existingWeight = existingStrength ?? (existing is not null
            ? weight(existing.Relationship) * parameters.TrustFloor
            : -1f);
        float receivedWeight = weight(item.Relationship) * trust * item.Certainty;

        if (existing is not null && existingWeight >= receivedWeight)
        {
            return false;
        }

        graph.AddEdge(learner, new Edge(from, to, item.Relationship));
        return true;
    }

    // internal, а не private: SocialDynamicsEngine.ComputeTrust делегирует сюда после поиска
    // узлов, чтобы правило «доверие из ребра learner → source с клампом в [trustFloor, 1]»
    // существовало в одном экземпляре (Г5).
    internal static float ComputeTrust(
        DeepGraph graph, INode learner, INode source, Func<IRelationship, float> trustOf, float trustFloor)
    {
        var relationEdge = graph.GetEdge<SocialRelation>(learner, source);
        float rawTrust = relationEdge is not null ? trustOf(relationEdge.Relationship) : 0f;
        return Math.Clamp(rawTrust, trustFloor, 1f);
    }
}
