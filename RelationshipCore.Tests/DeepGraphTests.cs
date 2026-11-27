using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;

namespace RelationshipCore.Tests;

public class DeepGraphTests
{
    private static readonly IRelationship Friend = new NamedRelationship("FRIEND");
    private static readonly IRelationship Enemy = new NamedRelationship("ENEMY");

    [Fact]
    public void AddDirectEdge_IsRetrievableAsDirectEdge()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);

        graph.AddDirectEdge(new Edge(alice, bob, Friend));

        Assert.True(graph.HasEdge(alice, bob));
        Assert.Single(graph.GetDirectEdges(alice));
        Assert.Empty(graph.GetIndirectEdges(alice));
    }

    [Fact]
    public void AddEdge_WithDifferentOwner_IsIndirect()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var carol = new Node(3);

        // Керол считает (возможно, ошибочно), что Alice и Bob враги — косвенное ребро
        graph.AddEdge(carol, new Edge(alice, bob, Enemy));

        Assert.Empty(graph.GetDirectEdges(carol));
        Assert.Single(graph.GetIndirectEdges(carol));
        Assert.False(graph.HasEdge(alice, bob));
    }

    [Fact]
    public void AddEdge_Duplicate_UpdatesRelationshipInsteadOfDuplicating()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);

        graph.AddDirectEdge(new Edge(alice, bob, Friend));
        graph.AddDirectEdge(new Edge(alice, bob, Enemy));

        var edges = graph.GetDirectEdges(alice);

        var edge = Assert.Single(edges);
        Assert.True(edge.Relationship.Matches(Enemy));
    }

    [Fact]
    public void AddCommonEdge_CreatesBothDirections()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);

        graph.AddCommonEdge(alice, bob, Friend, Friend);

        Assert.True(graph.HasEdge(alice, bob));
        Assert.True(graph.HasEdge(bob, alice));
    }

    [Fact]
    public void WithRelationship_ReturnsMatchingTargets()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var carol = new Node(3);

        graph.AddDirectEdge(new Edge(alice, bob, Friend));
        graph.AddDirectEdge(new Edge(alice, carol, Enemy));

        var friends = graph.WithRelationship(alice, Friend);

        Assert.Single(friends);
        Assert.Equal(bob.EntityId, friends[0].EntityId);
    }

    [Fact]
    public void WithRelationshipTo_ReturnsMatchingSources()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var carol = new Node(3);

        graph.AddDirectEdge(new Edge(alice, carol, Friend));
        graph.AddDirectEdge(new Edge(bob, carol, Enemy));

        var friendsOfCarol = graph.WithRelationshipTo(carol, Friend);

        Assert.Single(friendsOfCarol);
        Assert.Equal(alice.EntityId, friendsOfCarol[0].EntityId);
    }

    [Fact]
    public void AddEdge_DifferentRelationshipTypes_SamePair_CoexistWithoutClobbering()
    {
        // WideEdge (дисс. О'Коннора §6.2.6): структурное MEMBER (NamedRelationship) и динамическое
        // SocialRelation слоя Ochs между одной и той же парой узлов не должны конфликтовать за слот.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var member = new NamedRelationship("MEMBER");
        var social = new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f);

        graph.AddDirectEdge(new Edge(alice, bob, member));
        graph.AddDirectEdge(new Edge(alice, bob, social));

        Assert.Equal(2, graph.GetEdges(alice, alice, bob).Count);
        Assert.True(graph.GetEdge<NamedRelationship>(alice, bob)!.Relationship.Matches(member));
        Assert.Equal(social, graph.GetEdge<SocialRelation>(alice, bob)!.Relationship);
    }

    [Fact]
    public void AddEdge_SameRelationshipTypeAgain_StillUpsertsWithoutDuplicating()
    {
        // Регрессия: обновление ОДНОГО И ТОГО ЖЕ типа Relationship должно по-прежнему заменять
        // существующее ребро, а не плодить дубликаты внутри одного типа.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);

        graph.AddDirectEdge(new Edge(alice, bob, new SocialRelation(0.1f, 0f, 0f, 0f)));
        graph.AddDirectEdge(new Edge(alice, bob, new SocialRelation(0.9f, 0f, 0f, 0f)));

        Assert.Single(graph.GetEdges(alice, alice, bob));
        var relation = (SocialRelation)graph.GetEdge<SocialRelation>(alice, bob)!.Relationship;
        Assert.Equal(0.9f, relation.Liking);
    }

    [Fact]
    public void GetEdge_Untyped_ReturnsFirstMatchRegardlessOfType()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        graph.AddDirectEdge(new Edge(alice, bob, Friend));
        graph.AddDirectEdge(new Edge(alice, bob, new SocialRelation(0.2f, 0f, 0f, 0f)));

        // Untyped GetEdge не гарантирует, КАКОЙ из двух типов вернётся — только что ребро есть.
        Assert.NotNull(graph.GetEdge(alice, bob));
        Assert.Equal(2, graph.GetEdges(alice, alice, bob).Count);
    }

    [Fact]
    public void RemoveDirectEdge_RemovesIt()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var edge = new Edge(alice, bob, Friend);
        graph.AddDirectEdge(edge);

        var removed = graph.RemoveDirectEdge(edge);

        Assert.True(removed);
        Assert.False(graph.HasEdge(alice, bob));
    }

    [Fact]
    public void WithRelationshipTo_UsesIndex_SameResults()
    {
        // Набор прямых и косвенных рёбер, включая owner==to и несколько рёбер на одну цель.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var carol = new Node(3);
        var dave = new Node(4);

        // Прямые рёбра к Carol: два от Alice (Friend + SocialRelation), одно от Bob.
        graph.AddDirectEdge(new Edge(alice, carol, Friend));
        graph.AddDirectEdge(new Edge(alice, carol, new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f)));
        graph.AddDirectEdge(new Edge(bob, carol, Enemy));

        // Прямое ребро к себе (owner == to).
        graph.AddDirectEdge(new Edge(carol, carol, Friend));

        // Косвенное ребро от Dave про Alice -> Carol — не должно попасть в WithRelationshipTo.
        graph.AddEdge(dave, new Edge(alice, carol, Friend));

        var friendsOfCarol = graph.WithRelationshipTo(carol, Friend);
        var enemiesOfCarol = graph.WithRelationshipTo(carol, Enemy);

        Assert.Equal(2, friendsOfCarol.Count);
        Assert.Contains(friendsOfCarol, n => n.EntityId == alice.EntityId);
        Assert.Contains(friendsOfCarol, n => n.EntityId == carol.EntityId);
        Assert.Single(enemiesOfCarol);
        Assert.Equal(bob.EntityId, enemiesOfCarol[0].EntityId);
    }

    [Fact]
    public void WithRelationshipTo_AfterRemoveEdge_Updated()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var edge = new Edge(alice, bob, Friend);
        graph.AddDirectEdge(edge);

        graph.RemoveDirectEdge(edge);

        Assert.Empty(graph.WithRelationshipTo(bob, Friend));
    }

    [Fact]
    public void WithRelationshipTo_AfterRemoveNode_Updated()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        graph.AddDirectEdge(new Edge(alice, bob, Friend));

        graph.RemoveNode(alice);

        Assert.Empty(graph.WithRelationshipTo(bob, Friend));
    }

    [Fact]
    public void WithRelationshipTo_AfterClearEdges_Updated()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        graph.AddDirectEdge(new Edge(alice, bob, Friend));

        graph.ClearEdges(alice);

        Assert.Empty(graph.WithRelationshipTo(bob, Friend));
    }

    [Fact]
    public void RemoveNode_DanglingEdges_DocumentedBehavior()
    {
        // Документированное поведение: RemoveNode удаляет только собственные рёбра узла.
        // Входящее ребро у другого владельца остаётся, даже если его To указывает на удалённый узел.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        graph.AddNode(alice);
        graph.AddNode(bob);

        var edge = new Edge(alice, bob, Friend);
        graph.AddDirectEdge(edge);

        graph.RemoveNode(bob);

        Assert.Null(graph.GetNode(bob.EntityId));
        Assert.Single(graph.GetEdges(alice));
        Assert.Equal(bob.EntityId, graph.GetEdges(alice)[0].To.EntityId);
    }

    [Fact]
    public void RemoveEdge_ByFromToAndType_DeletesWithoutReference()
    {
        // E4-K4: удаление ребра по паре (from, to) и типу Relationship, не сохраняя исходный IEdge.
        // Весь остальной API графа адресуется по EntityId — RemoveEdge(IEdge) был исключением.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var social = new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f);
        graph.AddDirectEdge(new Edge(alice, bob, social));
        // Не сохраняем ссылку на Edge — эмулируем «исходный объект потерян».

        bool removed = graph.RemoveEdge(alice, alice, bob, typeof(SocialRelation));

        Assert.True(removed);
        Assert.Null(graph.GetEdge<SocialRelation>(alice, bob));
    }

    [Fact]
    public void RemoveEdge_ByFromToOnly_DeletesFirstOfWideEdge()
    {
        // E4-K4: при relationshipType=null удаляется первое найденное ребро пары (WideEdge).
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        graph.AddDirectEdge(new Edge(alice, bob, new NamedRelationship("MEMBER")));
        graph.AddDirectEdge(new Edge(alice, bob, new SocialRelation(0.5f, 0f, 0f, 0f)));

        bool removed = graph.RemoveEdge(alice, alice, bob);

        Assert.True(removed);
        Assert.Single(graph.GetEdges(alice, alice, bob));
    }

    [Fact]
    public void RemoveEdges_RemovesAllParallelRelationships()
    {
        // E4-K4: RemoveEdges удаляет ВСЕ параллельные Relationship пары (WideEdge) и возвращает число.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        graph.AddDirectEdge(new Edge(alice, bob, new NamedRelationship("MEMBER")));
        graph.AddDirectEdge(new Edge(alice, bob, new SocialRelation(0.5f, 0f, 0f, 0f)));

        int removed = graph.RemoveEdges(alice, alice, bob);

        Assert.Equal(2, removed);
        Assert.Empty(graph.GetEdges(alice, alice, bob));
    }

    [Fact]
    public void RemoveEdge_ByType_MissingEdge_ReturnsFalse()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);

        Assert.False(graph.RemoveEdge(alice, alice, bob, typeof(SocialRelation)));
        Assert.Equal(0, graph.RemoveEdges(alice, alice, bob));
    }

    [Fact]
    public void GetEdges_ReturnedView_CannotMutateGraphOrReverseIndex()
    {
        // A-01: GetEdges(INode) возвращает живое read-only представление внутреннего списка,
        // а не сам List<IEdge> — мутация хранилища через приведение результата не проходит:
        // попытка бросает NotSupportedException и не меняет ни список рёбер, ни _edgesByTarget.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var edge = new Edge(alice, bob, Friend);
        graph.AddDirectEdge(edge);

        var view = graph.GetEdges(alice);

        Assert.IsNotType<List<IEdge>>(view);
        var mutableView = Assert.IsAssignableFrom<IList<IEdge>>(view);
        Assert.Throws<NotSupportedException>(() => mutableView.Remove(edge));

        // Попытка мутации ничего не изменила: ребро на месте, обратный индекс отвечает.
        Assert.Single(graph.GetEdges(alice));
        Assert.Equal(alice.EntityId, Assert.Single(graph.WithRelationshipTo(bob, Friend)).EntityId);

        // Представление живое (без защитной копии): рёбра, добавленные позже через API
        // графа, видны в ранее выданном view.
        var carol = new Node(3);
        graph.AddDirectEdge(new Edge(alice, carol, Enemy));
        Assert.Equal(2, view.Count);
    }

    [Fact]
    public void RemoveEdge_UnknownOwner_DoesNotRegisterOwner()
    {
        // C-01: удаление ребра у владельца, которого нет в графе, — no-op: RemoveEdge не
        // должен побочно регистрировать узел (через MutableEdgesOf), меняя Count графа.
        var graph = new DeepGraph();
        var stranger = new Node(1);
        var edge = new Edge(stranger, new Node(2), Friend);

        bool removed = graph.RemoveEdge(stranger, edge);

        Assert.False(removed);
        Assert.Equal(0, graph.Count);
        Assert.Null(graph.GetNode(stranger.EntityId));
    }
}
