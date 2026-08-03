namespace RelationshipCore.Graphs;

/// <summary>
/// Хранилище графа: узлы и списки рёбер, индексированные по EntityId (Dictionary, не линейный поиск).
/// Не знает про семантику прямых/косвенных рёбер — см. <see cref="DeepGraph"/>.
/// </summary>
public class Graph
{
    private readonly Dictionary<int, INode> _nodes = new();
    private readonly Dictionary<int, List<IEdge>> _edges = new();

    public int Count => _nodes.Count;

    public IReadOnlyCollection<INode> Nodes => _nodes.Values;

    public bool IsGraphed(INode node) => _nodes.ContainsKey(node.EntityId);

    public bool HasEdges(INode node) => _edges.TryGetValue(node.EntityId, out var edges) && edges.Count > 0;

    /// <summary>
    /// Добавляет узел в граф. Идемпотентно: повторное добавление того же экземпляра — no-op,
    /// возвращает false. Возвращает true, если узел был добавлен; false, если узел с этим
    /// EntityId уже зарегистрирован (любым экземпляром) (E4-K5).
    /// </summary>
    public bool AddNode(INode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (_nodes.TryAdd(node.EntityId, node))
        {
            _edges.Add(node.EntityId, new List<IEdge>());
            return true;
        }

        return false;
    }

    /// <summary>
    /// Добавляет узел, бросая <see cref="ArgumentException"/>, если EntityId уже занят
    /// ДРУГИМ экземпляром (повторное добавление того же экземпляра — no-op). Используется
    /// в WPF, чтобы новый персонаж случайно не унаследовал чужой узел с рёбрами (E4-K5, E6-W3).
    /// </summary>
    public void AddNodeOrThrow(INode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (_nodes.TryGetValue(node.EntityId, out var existing) && !ReferenceEquals(existing, node))
        {
            throw new ArgumentException(
                $"Узел с EntityId {node.EntityId} уже зарегистрирован другим экземпляром.", nameof(node));
        }

        AddNode(node);
    }

    /// <summary>
    /// Удаляет узел и все рёбра, хранящиеся у него (owner == node).
    /// Рёбра других узлов, указывающие на удаляемый (edge.To == этот узел), НЕ удаляются.
    /// Вызывающий код обязан предварительно удалить входящие рёбра
    /// (см. <see cref="DeepGraph.WithRelationshipTo"/>) или гарантировать их отсутствие.
    /// Каскадное удаление — осознанно отложено.
    /// </summary>
    public virtual bool RemoveNode(INode node)
    {
        _edges.Remove(node.EntityId);
        return _nodes.Remove(node.EntityId);
    }

    public INode? GetNode(int entityId) => _nodes.TryGetValue(entityId, out var node) ? node : null;

    /// <summary>Рёбра, хранящиеся "у" данного узла — могут быть как прямыми, так и косвенными.</summary>
    protected IReadOnlyList<IEdge> EdgesOf(INode node) =>
        _edges.TryGetValue(node.EntityId, out var edges) ? edges : Array.Empty<IEdge>();

    /// <summary>То же самое, но регистрирует узел в графе, если его там ещё нет.</summary>
    protected List<IEdge> MutableEdgesOf(INode node)
    {
        if (!_edges.TryGetValue(node.EntityId, out var edges))
        {
            AddNode(node);
            edges = _edges[node.EntityId];
        }

        return edges;
    }
}
