using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;

namespace RelationshipCore.Tests;

public class HistoryEdgeTests
{
    private static readonly IRelationship Friend = new NamedRelationship("FRIEND");
    private static readonly IRelationship Enemy = new NamedRelationship("ENEMY");
    private static readonly IRelationship Rival = new NamedRelationship("RIVAL");

    [Fact]
    public void Constructor_SetsInitialRelationshipAsCurrentAndAsOnlyHistoryEntry()
    {
        var alice = new Node(1);
        var bob = new Node(2);

        var edge = new HistoryEdge(alice, bob, Friend);

        Assert.True(edge.Relationship.Matches(Friend));
        Assert.Single(edge.History);
        Assert.Equal(1, edge.Count);
    }

    [Fact]
    public void SettingRelationship_AppendsToHistoryInsteadOfReplacing()
    {
        var alice = new Node(1);
        var bob = new Node(2);
        var edge = new HistoryEdge(alice, bob, Friend);

        edge.Relationship = Enemy;
        edge.Relationship = Rival;

        Assert.Equal(3, edge.Count);
        Assert.True(edge.Relationship.Matches(Rival)); // текущее — последнее установленное
    }

    [Fact]
    public void History_ReturnsAllValuesOldestToNewest()
    {
        var alice = new Node(1);
        var bob = new Node(2);
        var edge = new HistoryEdge(alice, bob, Friend);

        edge.Relationship = Enemy;
        edge.Relationship = Rival;

        Assert.True(edge.History[0].Matches(Friend));
        Assert.True(edge.History[1].Matches(Enemy));
        Assert.True(edge.History[2].Matches(Rival));
    }

    [Fact]
    public void PreviousRelationship_ReturnsCorrectPastValue()
    {
        var alice = new Node(1);
        var bob = new Node(2);
        var edge = new HistoryEdge(alice, bob, Friend);
        edge.Relationship = Enemy;
        edge.Relationship = Rival;

        Assert.True(edge.PreviousRelationship(1)!.Matches(Enemy));
        Assert.True(edge.PreviousRelationship(2)!.Matches(Friend));
    }

    [Fact]
    public void PreviousRelationship_BeyondHistoryLength_ReturnsNull()
    {
        var alice = new Node(1);
        var bob = new Node(2);
        var edge = new HistoryEdge(alice, bob, Friend);

        Assert.Null(edge.PreviousRelationship(1));
        Assert.Null(edge.PreviousRelationship(100));
    }

    [Fact]
    public void DeepGraph_AddEdge_OnExistingHistoryEdge_AppendsRatherThanReplacing()
    {
        // Ключевая интеграция: DeepGraph.AddEdge вызывает Relationship-сеттер УЖЕ НАЙДЕННОГО ребра.
        // Если это ребро — HistoryEdge, а апдейт пришёл через обычный throwaway Edge (как это
        // делает SocialDynamicsEngine.UpdateRelation), запись в историю происходит автоматически,
        // без изменений вызывающего кода.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);

        graph.AddDirectEdge(new HistoryEdge(alice, bob, Friend));
        graph.AddDirectEdge(new Edge(alice, bob, Enemy)); // throwaway Edge, не HistoryEdge

        var stored = graph.GetEdge(alice, bob);
        Assert.IsType<HistoryEdge>(stored);

        var historyEdge = (HistoryEdge)stored!;
        Assert.Equal(2, historyEdge.Count);
        Assert.True(historyEdge.History[0].Matches(Friend));
        Assert.True(historyEdge.Relationship.Matches(Enemy));
    }

    [Fact]
    public void HistoryEdge_ExceedingCap_DropsOldest()
    {
        // E4-K7: при превышении MaxHistory вытесняются САМЫЕ СТАРЫЕ записи, текущее остаётся доступным.
        var alice = new Node(1);
        var bob = new Node(2);
        var edge = new HistoryEdge(alice, bob, Friend) { MaxHistory = 3 };
        edge.Relationship = Enemy;
        edge.Relationship = Rival;

        // MaxHistory=3, добавлено 3 значения (Friend, Enemy, Rival) — все на месте.
        Assert.Equal(3, edge.Count);
        Assert.True(edge.History[0].Matches(Friend));

        // Четвёртое значение вытесняет самое старое (Friend).
        edge.Relationship = new NamedRelationship("FOE");

        Assert.Equal(3, edge.Count);
        Assert.False(edge.History[0].Matches(Friend));   // вытеснено
        Assert.True(edge.History[0].Matches(Enemy));     // теперь самое старое
        Assert.True(edge.Relationship.Matches(new NamedRelationship("FOE")));
    }

    [Fact]
    public void HistoryEdge_PreviousRelationship_StillCorrectAfterEviction()
    {
        // E4-K7: PreviousRelationship корректно возвращает null, когда запрошенная глубина
        // была вытеснена, даже если формально Count достаточен.
        var alice = new Node(1);
        var bob = new Node(2);
        var edge = new HistoryEdge(alice, bob, Friend) { MaxHistory = 2 };
        edge.Relationship = Enemy;
        edge.Relationship = Rival;  // вытесняет Friend

        Assert.Equal(2, edge.Count);
        Assert.True(edge.PreviousRelationship(1)!.Matches(Enemy)); // есть
        Assert.Null(edge.PreviousRelationship(2));                 // Friend вытеснен
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void HistoryEdge_NonPositiveMaxHistory_Throws(int maxHistory)
    {
        // Г3: при MaxHistory ≤ 0 ёмкость кольца обращается в ноль, а первая запись уже сделана
        // конструктором под умолчанием — чтение Relationship делило бы по модулю нуля.
        // Инвариант отсекается при конструировании.
        var alice = new Node(1);
        var bob = new Node(2);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => new HistoryEdge(alice, bob, Friend) { MaxHistory = maxHistory });
    }

    [Fact]
    public void HistoryEdge_DefaultMaxHistory_Is1024()
    {
        var alice = new Node(1);
        var bob = new Node(2);
        var edge = new HistoryEdge(alice, bob, Friend);

        Assert.Equal(1024, edge.MaxHistory);
    }

    [Fact]
    public void HistoryEdge_WriteDuringEnumeration_ThrowsFailFast()
    {
        // Hunyuan B2 (TASK_cleanup_pre_stageC_rev1.md, §2.4): запись в историю во время
        // перечисления — явная ошибка, а не молчаливое чтение меняющегося буфера.
        var alice = new Node(1);
        var bob = new Node(2);
        var edge = new HistoryEdge(alice, bob, Friend);

        var ex = Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var _ in edge.History)
            {
                edge.Relationship = Friend; // запись во время обхода
            }
        });
        Assert.Contains("изменена", ex.Message);
    }
}
