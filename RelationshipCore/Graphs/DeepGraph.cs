using RelationshipCore.Edges;

namespace RelationshipCore.Graphs;

/// <summary>
/// Граф с семантикой прямых и косвенных рёбер (раздел 3.1 диссертации O'Connor).
/// Прямое ребро хранится у узла edge.From — это собственное отношение узла.
/// Косвенное ребро хранится у узла, отличного от edge.From, — это предположение
/// узла-владельца об отношении двух других сущностей (слухи, обман, неполное знание).
///
/// Поддерживает несколько параллельных Relationship РАЗНЫХ типов между одной и той же парой
/// узлов ("WideEdge", дисс. О'Коннора §6.2.6, Future Work — сам автор такое не реализовал, только
/// предложил): AddEdge перезаписывает существующее ребро только если у него ТОТ ЖЕ рантайм-тип
/// Relationship; ребро другого типа между той же парой добавляется отдельно. Нужно, когда на одной
/// паре узлов одновременно живут структурное отношение слоя O'Connor (например, MEMBER) и
/// динамическое SocialRelation слоя Ochs — они не должны конфликтовать за один слот.
/// </summary>
public class DeepGraph : Graph
{
    /// <summary>
    /// Обратный индекс: для каждой целевой сущности хранит прямые рёбра, которые на неё
    /// указывают (edge.From == owner). Поддерживается синхронно с основным хранилищем рёбер.
    /// Используется <see cref="WithRelationshipTo"/> вместо полного обхода графа.
    /// </summary>
    private readonly Dictionary<int, List<IEdge>> _edgesByTarget = new();

    /// <summary>Есть ли прямое ребро from -&gt; to.</summary>
    public bool HasEdge(INode from, INode to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return GetEdge(from, to) is not null;
    }

    /// <summary>Есть ли у owner (прямое или косвенное) ребро from -&gt; to.</summary>
    public bool NodeHasEdge(INode owner, INode from, INode to)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return FindEdge(owner, from, to) is not null;
    }

    /// <summary>
    /// Добавляет ребро в список owner. Если у owner уже есть ребро с тем же From/To И ТЕМ ЖЕ
    /// рантайм-типом Relationship (а для типов с <see cref="IKnowledgeIdentity"/> — ещё и с тем
    /// же ключом знания), обновляет его Relationship вместо добавления дубликата.
    /// Ребро с ДРУГИМ типом Relationship между той же парой (from,to) добавляется отдельно, не
    /// перезаписывая существующее — см. WideEdge, дисс. О'Коннора §6.2.6: одна пара узлов может
    /// одновременно нести несколько параллельных Relationship разных типов (например, структурное
    /// MEMBER слоя O'Connor и динамический SocialRelation слоя Ochs), и они не должны конфликтовать
    /// за один слот. Знания с разным содержимым одного типа (два ActionKnowledge о разных
    /// действиях одной пары) тоже сосуществуют параллельно (ключ знания, §6 задания
    /// TASK_implementation_state_integrity_rev1.md).
    /// </summary>
    public void AddEdge(INode owner, IEdge edge)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(edge);
        var existing = FindEdgeByRelationship(owner, edge.From, edge.To, edge.Relationship);
        if (existing is not null)
        {
            existing.Relationship = edge.Relationship;
        }
        else
        {
            MutableEdgesOf(owner).Add(edge);
            AddEdgeToTargetIndex(edge, owner);
        }
    }

    /// <summary>Добавляет прямое ребро — сохраняет его в списке узла edge.From.</summary>
    public void AddDirectEdge(IEdge edge)
    {
        ArgumentNullException.ThrowIfNull(edge);
        AddEdge(edge.From, edge);
    }

    /// <summary>
    /// Добавляет пару встречных прямых рёбер from-&gt;to и to-&gt;from. Используется, когда связь
    /// по своей природе взаимна, но каждая сторона хранит и может независимо менять свою копию
    /// отношения (Relationship несимметричен, см. SocialRelation в модели Ochs).
    /// </summary>
    public void AddCommonEdge(INode from, INode to, IRelationship relationship, IRelationship reverseRelationship)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(relationship);
        ArgumentNullException.ThrowIfNull(reverseRelationship);
        AddDirectEdge(new Edge(from, to, relationship));
        AddDirectEdge(new Edge(to, from, reverseRelationship));
    }

    /// <summary>
    /// Все рёбра, хранящиеся у узла (и прямые, и косвенные) — живое read-only представление
    /// внутреннего списка (A-01): оно отражает последующие изменения через API графа и не
    /// копирует рёбра, но изменить через него хранилище нельзя — результат не является
    /// List&lt;IEdge&gt;, а попытка мутации через <see cref="IList{IEdge}"/> бросает
    /// NotSupportedException и не трогает ни основной словарь рёбер, ни
    /// <see cref="_edgesByTarget"/>. Для отсутствующего узла возвращает уже готовое пустое
    /// представление <see cref="Graph.EdgesOf"/>.
    /// </summary>
    public IReadOnlyList<IEdge> GetEdges(INode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var edges = EdgesOf(node);
        return edges is List<IEdge> list ? list.AsReadOnly() : edges;
    }

    /// <summary>
    /// Прямые рёбра узла — те, где сам узел является источником (From). Ленивая фильтрация без
    /// аллокации списка (E4-P4); вызывающему, кому нужен именно список, надо явно вызвать ToList().
    /// </summary>
    public IEnumerable<IEdge> GetDirectEdges(INode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return EdgesOf(node).Where(e => e.From.EntityId == node.EntityId);
    }

    /// <summary>
    /// Косвенные рёбра узла — его предположения об отношениях между двумя другими сущностями;
    /// не обязательно совпадают с реальным прямым ребром между ними. Ленивая фильтрация (E4-P4).
    /// </summary>
    public IEnumerable<IEdge> GetIndirectEdges(INode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return EdgesOf(node).Where(e => e.From.EntityId != node.EntityId);
    }

    /// <summary>
    /// Прямое ребро from -&gt; to, если оно есть. Если между этой парой узлов хранится несколько
    /// Relationship разных типов (WideEdge, см. AddEdge), возвращает ПЕРВОЕ найденное — для
    /// однозначного результата, когда типов несколько, используйте <see cref="GetEdge{TRelationship}"/>.
    /// </summary>
    public IEdge? GetEdge(INode from, INode to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return FindEdge(from, from, to);
    }

    /// <summary>Прямое ребро from -&gt; to с Relationship ровно типа TRelationship — однозначный доступ при нескольких параллельных типах между одной парой узлов (WideEdge).</summary>
    public IEdge? GetEdge<TRelationship>(INode from, INode to) where TRelationship : IRelationship
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return FindEdge(from, from, to, typeof(TRelationship));
    }

    /// <summary>Ребро from -&gt; to так, как его хранит owner (может быть косвенным, если owner != from).</summary>
    public IEdge? GetNodeEdge(INode owner, INode from, INode to)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return FindEdge(owner, from, to);
    }

    /// <summary>То же самое, но с уточнением типа Relationship — см. GetEdge&lt;TRelationship&gt;.</summary>
    public IEdge? GetNodeEdge<TRelationship>(INode owner, INode from, INode to) where TRelationship : IRelationship
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return FindEdge(owner, from, to, typeof(TRelationship));
    }

    /// <summary>
    /// То же самое, но тип Relationship передаётся как рантайм-значение — нужно, когда конкретный
    /// тип известен только во время выполнения (например, тип присланного слуха в ConnectionLearning).
    /// </summary>
    public IEdge? GetNodeEdge(INode owner, INode from, INode to, Type relationshipType)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(relationshipType);
        return FindEdge(owner, from, to, relationshipType);
    }

    /// <summary>
    /// Ребро owner'а для пары (from, to), несущее то же знание, что <paramref name="relationship"/>:
    /// тот же рантайм-тип, а для типов с <see cref="IKnowledgeIdentity"/> — ещё и тот же ключ
    /// знания (<see cref="IKnowledgeIdentity.SameKnowledge"/>). Это однозначный доступ там, где
    /// на одной паре сосуществуют разные знания одного типа (два ActionKnowledge о разных
    /// действиях): типизированные перегрузки по Type вернули бы первое попавшееся.
    /// </summary>
    public IEdge? GetNodeEdge(INode owner, INode from, INode to, IRelationship relationship)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(relationship);
        return FindEdgeByRelationship(owner, from, to, relationship);
    }

    /// <summary>
    /// Все рёбра, которые owner хранит для конкретной пары from-&gt;to, независимо от типа
    /// Relationship (WideEdge "как есть", без комбинирующей функции — дисс. О'Коннора §6.2.6).
    /// </summary>
    public IReadOnlyList<IEdge> GetEdges(INode owner, INode from, INode to)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return EdgesOf(owner)
            .Where(e => e.From.EntityId == from.EntityId && e.To.EntityId == to.EntityId)
            .ToList();
    }

    /// <summary>
    /// Удаляет ребро, хранящееся у owner, по ссылке на IEdge. Неизвестный владелец —
    /// no-op с результатом false (C-01): узел не регистрируется, Count и обратный индекс
    /// не меняются. Рёбра удаляются только у зарегистрированных владельцев.
    /// </summary>
    public bool RemoveEdge(INode owner, IEdge edge)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(edge);
        if (!IsGraphed(owner))
        {
            return false;
        }

        bool removed = MutableEdgesOf(owner).Remove(edge);
        if (removed)
        {
            RemoveEdgeFromTargetIndex(edge, owner);
        }

        return removed;
    }

    public bool RemoveDirectEdge(IEdge edge)
    {
        ArgumentNullException.ThrowIfNull(edge);
        return RemoveEdge(edge.From, edge);
    }

    /// <summary>
    /// Удаляет ребро у owner по паре (from, to) и (опционально) типу Relationship — вся остальная
    /// адресация графа идёт по EntityId, а не по ссылке на IEdge (E4-K4). При relationshipType=null
    /// удаляется первое найденное ребро пары. Возвращает true, если ребро было найдено и удалено.
    /// </summary>
    public bool RemoveEdge(INode owner, INode from, INode to, Type? relationshipType = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        var edge = FindEdge(owner, from, to, relationshipType);
        return edge is not null && RemoveEdge(owner, edge);
    }

    /// <summary>
    /// Удаляет ВСЕ рёбра пары (from, to) у owner независимо от типа Relationship (WideEdge).
    /// Возвращает число удалённых рёбер.
    /// </summary>
    public int RemoveEdges(INode owner, INode from, INode to)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        var edges = GetEdges(owner, from, to);
        int removed = 0;
        foreach (var edge in edges)
        {
            if (RemoveEdge(owner, edge))
            {
                removed++;
            }
        }

        return removed;
    }

    public bool ClearEdges(INode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!IsGraphed(node))
        {
            return false;
        }

        foreach (var edge in GetDirectEdges(node))
        {
            RemoveEdgeFromTargetIndex(edge, node);
        }

        MutableEdgesOf(node).Clear();
        return true;
    }

    public override bool RemoveNode(INode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        foreach (var edge in GetEdges(node))
        {
            RemoveEdgeFromTargetIndex(edge, node);
        }

        return base.RemoveNode(node);
    }

    /// <summary>Узлы, к которым node имеет прямое ребро с отношением, совпадающим (Matches) с заданным.</summary>
    public IReadOnlyList<INode> WithRelationship(INode node, IRelationship relationship)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(relationship);
        return GetDirectEdges(node)
            .Where(e => e.Relationship.Matches(relationship))
            .Select(e => e.To)
            .ToList();
    }

    /// <summary>Узлы, чьи прямые рёбра указывают на node с отношением, совпадающим (Matches) с заданным.</summary>
    public IReadOnlyList<INode> WithRelationshipTo(INode node, IRelationship relationship)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(relationship);
        if (!_edgesByTarget.TryGetValue(node.EntityId, out var edges))
        {
            return Array.Empty<INode>();
        }

        return edges
            .Where(e => e.Relationship.Matches(relationship))
            .Select(e => e.From)
            .ToList();
    }

    /// <summary>
    /// Ищет ребро owner'а по паре (from,to); если relationshipType задан, дополнительно требует
    /// точного совпадения рантайм-типа Relationship — так несколько параллельных Relationship
    /// разных типов между одной парой узлов (WideEdge) не путаются друг с другом.
    /// Внимание: при нескольких знаниях одного типа на паре (разные ActionKnowledge) возвращает
    /// ПЕРВОЕ найденное — для однозначного доступа используйте перегрузку
    /// <see cref="GetNodeEdge(INode, INode, INode, IRelationship)"/>.
    /// </summary>
    private IEdge? FindEdge(INode owner, INode from, INode to, Type? relationshipType = null)
    {
        foreach (var edge in EdgesOf(owner))
        {
            if (edge.From.EntityId == from.EntityId && edge.To.EntityId == to.EntityId &&
                (relationshipType is null || edge.Relationship.GetType() == relationshipType))
            {
                return edge;
            }
        }

        return null;
    }

    /// <summary>
    /// Ищет ребро owner'а по паре (from,to), несущее то же знание, что <paramref name="relationship"/>:
    /// типа <paramref name="relationship"/> и — для <see cref="IKnowledgeIdentity"/> — с тем же
    /// ключом знания. Это и есть «слот upsert» для <see cref="AddEdge"/>.
    /// </summary>
    private IEdge? FindEdgeByRelationship(INode owner, INode from, INode to, IRelationship relationship)
    {
        foreach (var edge in EdgesOf(owner))
        {
            if (edge.From.EntityId == from.EntityId && edge.To.EntityId == to.EntityId &&
                SameRelationshipSlot(edge.Relationship, relationship))
            {
                return edge;
            }
        }

        return null;
    }

    /// <summary>
    /// Занимают ли два Relationship один слот upsert: рантайм-типы равны, а если тип несёт
    /// <see cref="IKnowledgeIdentity"/>, дополнительно совпадает ключ знания. Для типов без
    /// ключа знания (SocialRelation, MemberRelationship) поведение прежнее — один слот на тип.
    /// </summary>
    private static bool SameRelationshipSlot(IRelationship existing, IRelationship candidate)
    {
        if (existing.GetType() != candidate.GetType())
        {
            return false;
        }

        return existing is not IKnowledgeIdentity keyed || keyed.SameKnowledge(candidate);
    }

    /// <summary>
    /// Добавляет ребро в обратный индекс по цели. В индекс попадают только прямые рёбра
    /// (edge.From == owner), т.к. <see cref="WithRelationshipTo"/> работает только с прямыми.
    /// </summary>
    private void AddEdgeToTargetIndex(IEdge edge, INode owner)
    {
        if (edge.From.EntityId != owner.EntityId)
        {
            return;
        }

        if (!_edgesByTarget.TryGetValue(edge.To.EntityId, out var list))
        {
            list = new List<IEdge>();
            _edgesByTarget[edge.To.EntityId] = list;
        }

        list.Add(edge);
    }

    /// <summary>
    /// Удаляет ребро из обратного индекса по цели. См. <see cref="AddEdgeToTargetIndex"/>:
    /// удаляем только прямые рёбра.
    /// </summary>
    private void RemoveEdgeFromTargetIndex(IEdge edge, INode owner)
    {
        if (edge.From.EntityId != owner.EntityId)
        {
            return;
        }

        if (_edgesByTarget.TryGetValue(edge.To.EntityId, out var list))
        {
            list.Remove(edge);
            if (list.Count == 0)
            {
                _edgesByTarget.Remove(edge.To.EntityId);
            }
        }
    }
}
