using RelationshipCore.Graphs;

namespace RelationshipCore.Groups;

/// <summary>
/// Источник знания при групповом наследовании отношений.
/// </summary>
public enum KnowledgeSource
{
    /// <summary>Объективные рёбра группы (быстро, но персонаж «всеведущ»).</summary>
    Objective,
    /// <summary>Косвенные рёбра, хранящиеся у самого члена (дисс. О'Коннора, 3.1.1).</summary>
    MemberBelief,
}

/// <summary>
/// Групповая семантика поверх DeepGraph (дисс. О'Коннора, раздел 3.4.1, рис. 3.3-3.4): членство
/// через MemberRelationship, наследование отношений группы её членами ("враг группы — враг каждого
/// члена") и broadcast-сообщений членам группы. Группа — обычный INode; ничто структурно не
/// отличает его от любого другого узла, кроме входящих MEMBER-рёбер от участников.
///
/// Членство в группе — объективный структурный факт слоя O'Connor: узел либо имеет прямое
/// MEMBER-ребро к группе, либо нет. Наследование отношений — субъективное знание: по умолчанию
/// оно опирается на косвенные рёбра, которые сам член знает об отношении группы к цели
/// (<see cref="KnowledgeSource.MemberBelief"/>). Это позволяет моделировать неполное или ложное
/// знание члена о врагах/союзниках группы.
/// </summary>
public static class GroupRelations
{
    /// <summary>Узлы, являющиеся прямыми MEMBER группы group (у кого прямое ребро member-&gt;group имеет Relationship MEMBER).</summary>
    public static IReadOnlyList<INode> MembersOf(DeepGraph graph, INode group)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(group);
        return graph.WithRelationshipTo(group, MemberRelationship.Instance);
    }

    /// <summary>Группы, MEMBER'ом которых является member.</summary>
    public static IReadOnlyList<INode> GroupsOf(DeepGraph graph, INode member)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(member);
        return graph.WithRelationship(member, MemberRelationship.Instance);
    }

    /// <summary>
    /// Есть ли у member отношение к target, совпадающее с pattern — напрямую, ИЛИ унаследованное
    /// от любой группы, MEMBER которой является member ("враг группы — враг каждого члена", рис. 3.3
    /// дисс. О'Коннора). Прямое отношение member-&gt;target, если оно совпадает с pattern, завершает
    /// поиск досрочно; иначе проверка продолжается по группам — личное несовпадение не блокирует
    /// групповое наследование.
    ///
    /// По умолчанию наследование опирается на знание члена (<see cref="KnowledgeSource.MemberBelief"/>):
    /// используются косвенные рёбра, которые member хранит об отношении группы к target. Для
    /// всеведущего режима — <see cref="KnowledgeSource.Objective"/>, при котором проверяются рёбра,
    /// хранящиеся непосредственно у группы.
    /// </summary>
    public static bool HasInheritedRelationship(
        DeepGraph graph,
        INode member,
        INode target,
        IRelationship pattern,
        KnowledgeSource source = KnowledgeSource.MemberBelief)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(pattern);
        // Перебираем ВСЕ рёбра пары (WideEdge): untyped GetEdge мог вернуть только первое найденное,
        // что приводит к молчаливому пропуску совпадения, если нужный Relationship — не первый.
        foreach (var direct in graph.GetEdges(member, member, target))
        {
            if (direct.Relationship.Matches(pattern))
            {
                return true;
            }
        }

        foreach (var group in GroupsOf(graph, member))
        {
            var edges = source switch
            {
                KnowledgeSource.Objective => graph.GetEdges(group, group, target),
                KnowledgeSource.MemberBelief => graph.GetEdges(member, group, target),
                _ => throw new ArgumentOutOfRangeException(nameof(source)),
            };

            foreach (var groupEdge in edges)
            {
                if (groupEdge.Relationship.Matches(pattern))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Рассылает message всем прямым MEMBER'ам group (дисс. О'Коннора, раздел 3.4.1: "A message is
    /// sent from Entity 'O' to the Group Entity 'G'. This in turn 'Broadcasts' the message to each
    /// of its members"). Самой group сообщение не доставляется — только участникам.
    /// </summary>
    public static void Broadcast(DeepGraph graph, INode group, IMessage message)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(message);
        foreach (var member in MembersOf(graph, group))
        {
            member.HandleMessage(message);
        }
    }
}
