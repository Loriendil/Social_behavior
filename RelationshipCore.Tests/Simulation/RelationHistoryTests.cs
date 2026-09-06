using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Политика создания рёбер SocialRelation в движке и семантика начального значения
/// (TASK_history_core.md, шаги 2-3): все рёбра социальных отношений — HistoryEdge,
/// SetInitialRelation сбрасывает историю к одной записи, API чтения начального/текущего
/// значения и удаления ребра.
/// </summary>
public class RelationHistoryTests
{
    private const int Alice = 1;
    private const int Bob = 2;

    private static readonly ActionId Help = new(1);

    private static readonly SocialRelation Initial =
        new(liking: 0.5f, dominance: 0f, familiarity: 0.2f, solidarity: 0f);

    private static SocialDynamicsEngine CreateEngine(out DeepGraph graph)
    {
        graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Help, 0.6f);

        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(Alice);
        engine.RegisterNpc(Bob);
        graph.AddNode(new Node(Alice));
        graph.AddNode(new Node(Bob));

        // Attitude к себе: без него ветка желательности в ComputeStimulus глушится
        // (attitude == 0), и «помощь» не породила бы эмоций, меняющих отношение.
        engine.GetState(Alice).Appraisal.SetAttitude(Alice, 0.9f);
        return engine;
    }

    private static void PerceiveHelp(SocialDynamicsEngine engine, float time) =>
        engine.Perceive(Alice, new GameEvent(Bob, Help, Alice, dc: 0.8f), time);

    private static IEdge? SocialEdge(DeepGraph graph) =>
        graph.GetEdge<SocialRelation>(graph.GetNode(Alice)!, graph.GetNode(Bob)!);

    [Fact]
    public void SetInitialRelation_CreatesHistoryEdge()
    {
        var engine = CreateEngine(out var graph);

        engine.SetInitialRelation(Alice, Bob, Initial);

        Assert.IsType<HistoryEdge>(SocialEdge(graph));
    }

    [Fact]
    public void Perceive_RelationFromZero_CreatesHistoryEdge()
    {
        // Главный тест шага 2: ребра не было, отношение рождается из восприятия —
        // наивная правка одной только SetInitialRelation дала бы здесь обычное Edge.
        var engine = CreateEngine(out var graph);

        PerceiveHelp(engine, time: 0f);

        var edge = SocialEdge(graph);
        Assert.IsType<HistoryEdge>(edge);
        // TASK_edge_lifecycle_core_rev4.md (Д1б): у ребра, родившегося в прогоне, нулевая
        // позиция истории — нейтральное отношение, от которого вычисление стартовало.
        var historyEdge = (HistoryEdge)edge!;
        Assert.Equal(2, historyEdge.Count);
        Assert.Equal(SocialRelation.Neutral, (SocialRelation)historyEdge.History[0]);
    }

    [Fact]
    public void FivePerceives_AppendToHistory_KeepingInitialAtZeroPosition()
    {
        var engine = CreateEngine(out var graph);
        engine.SetInitialRelation(Alice, Bob, Initial);

        for (int i = 0; i < 5; i++)
        {
            PerceiveHelp(engine, time: i);
        }

        var edge = (HistoryEdge)SocialEdge(graph)!;
        Assert.Equal(6, edge.Count); // начальное + пять обновлений
        Assert.True(edge.History[0].Matches(Initial));
    }

    [Fact]
    public void ParallelRelationshipOfOtherType_SurvivesCreateUpdateAndRemove()
    {
        var engine = CreateEngine(out var graph);
        var alice = graph.GetNode(Alice)!;
        var bob = graph.GetNode(Bob)!;
        var member = new NamedRelationship("MEMBER");
        graph.AddDirectEdge(new Edge(alice, bob, member));

        engine.SetInitialRelation(Alice, Bob, Initial);
        PerceiveHelp(engine, time: 0f);

        // Параллельное ребро пережило создание и обновление SocialRelation.
        Assert.True(graph.GetEdge<NamedRelationship>(alice, bob)!.Relationship.Matches(member));
        Assert.NotNull(graph.GetEdge<SocialRelation>(alice, bob));

        engine.RemoveRelation(Alice, Bob);

        // Удаление SocialRelation его тоже не задело.
        Assert.True(graph.GetEdge<NamedRelationship>(alice, bob)!.Relationship.Matches(member));
        Assert.Null(graph.GetEdge<SocialRelation>(alice, bob));
    }

    [Fact]
    public void SetInitialRelation_OverEdgeWithHistory_ResetsHistoryToSingleEntry()
    {
        var engine = CreateEngine(out var graph);
        engine.SetInitialRelation(Alice, Bob, Initial);
        for (int i = 0; i < 3; i++)
        {
            PerceiveHelp(engine, time: i);
        }

        Assert.Equal(4, ((HistoryEdge)SocialEdge(graph)!).Count);

        var newInitial = new SocialRelation(liking: -0.7f, dominance: 0.1f, familiarity: 0f, solidarity: 0f);
        engine.SetInitialRelation(Alice, Bob, newInitial);

        var edge = (HistoryEdge)SocialEdge(graph)!;
        Assert.Equal(1, edge.Count);
        Assert.True(edge.Relationship.Matches(newInitial));
        Assert.True(edge.History[0].Matches(newInitial));
    }

    [Fact]
    public void GetInitial_And_GetCurrentRelation_ReturnFirstAndLastValues()
    {
        var engine = CreateEngine(out _);
        engine.SetInitialRelation(Alice, Bob, Initial);
        PerceiveHelp(engine, time: 0f);
        PerceiveHelp(engine, time: 1f);

        var initial = engine.GetInitialRelation(Alice, Bob);
        var current = engine.GetCurrentRelation(Alice, Bob);

        Assert.NotNull(initial);
        Assert.NotNull(current);
        Assert.True(initial!.Matches(Initial));
        Assert.NotEqual(initial.Liking, current!.Liking); // начальное и текущее различаются
    }

    [Fact]
    public void GetInitial_And_GetCurrentRelation_ReturnNull_WhenNoEdge()
    {
        var engine = CreateEngine(out _);

        Assert.Null(engine.GetInitialRelation(Alice, Bob));
        Assert.Null(engine.GetCurrentRelation(Alice, Bob));

        // И когда узлов нет вовсе — тоже null, а не SocialRelation.Neutral.
        Assert.Null(engine.GetInitialRelation(7, 8));
        Assert.Null(engine.GetCurrentRelation(7, 8));
    }

    [Fact]
    public void RemoveRelation_RemovesEdgeWithHistory_SecondCallReturnsFalse()
    {
        var engine = CreateEngine(out var graph);
        engine.SetInitialRelation(Alice, Bob, Initial);
        PerceiveHelp(engine, time: 0f);

        Assert.True(engine.RemoveRelation(Alice, Bob));

        Assert.Null(SocialEdge(graph));
        Assert.Null(engine.GetInitialRelation(Alice, Bob));
        Assert.Null(engine.GetCurrentRelation(Alice, Bob));
        Assert.False(engine.RemoveRelation(Alice, Bob));
    }
}
