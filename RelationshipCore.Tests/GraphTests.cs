using RelationshipCore.Graphs;
using RelationshipCore.Nodes;

namespace RelationshipCore.Tests;

public class GraphTests
{
    [Fact]
    public void AddNode_RegistersNodeOnce()
    {
        var graph = new Graph();
        var alice = new Node(1);

        graph.AddNode(alice);
        graph.AddNode(alice);

        Assert.True(graph.IsGraphed(alice));
        Assert.Equal(1, graph.Count);
    }

    [Fact]
    public void RemoveNode_UnregistersNode()
    {
        var graph = new Graph();
        var alice = new Node(1);
        graph.AddNode(alice);

        var removed = graph.RemoveNode(alice);

        Assert.True(removed);
        Assert.False(graph.IsGraphed(alice));
    }

    [Fact]
    public void GetNode_ReturnsNullWhenMissing()
    {
        var graph = new Graph();

        Assert.Null(graph.GetNode(42));
    }

    [Fact]
    public void GetNode_ReturnsRegisteredNode()
    {
        var graph = new Graph();
        var alice = new Node(1);
        graph.AddNode(alice);

        Assert.Same(alice, graph.GetNode(1));
    }

    [Fact]
    public void AddNode_ReturnsTrueForNew_ReturnsFalseForDuplicate()
    {
        // E4-K5: AddNode возвращает bool (добавлен / уже был). Повторное добавление того же
        // экземпляра — идемпотентный no-op, false; другой экземпляр с тем же EntityId — тоже false.
        var graph = new Graph();
        var alice = new Node(1);

        Assert.True(graph.AddNode(alice));      // первый раз — добавлен
        Assert.False(graph.AddNode(alice));     // тот же экземпляр — идемпотентно, не добавлен
        Assert.False(graph.AddNode(new Node(1))); // другой экземпляр — тихо проигнорирован
        Assert.Equal(1, graph.Count);
    }

    [Fact]
    public void AddNodeOrThrow_SameInstance_IsIdempotent()
    {
        // E4-K5: повторное добавление того же экземпляра — no-op, исключения нет.
        var graph = new Graph();
        var alice = new Node(1);

        graph.AddNodeOrThrow(alice);
        graph.AddNodeOrThrow(alice);

        Assert.Equal(1, graph.Count);
        Assert.Same(alice, graph.GetNode(1));
    }

    [Fact]
    public void AddNodeOrThrow_DifferentInstanceWithSameId_Throws()
    {
        // E4-K5: коллизия EntityId с ДРУГИМ экземпляром — ArgumentException. Раньше AddNode
        // молча отбрасывал второй узел, и часть кода работала с одним экземпляром, часть с другим
        // (в WPF это приводило к наследованию чужого узла с рёбрами — см. E6-W3).
        var graph = new Graph();
        graph.AddNodeOrThrow(new Node(1));

        Assert.Throws<ArgumentException>(() => graph.AddNodeOrThrow(new Node(1)));
        Assert.Equal(1, graph.Count);
    }
}
