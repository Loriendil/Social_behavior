using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Настоящее начальное отношение (§9 TASK_implementation_state_integrity_rev1.md):
/// <see cref="SocialDynamicsEngine.GetInitialRelation"/> читает неизменное начальное значение
/// ребра, а не самую старую запись оставшегося окна истории; снапшот v9 хранит initial
/// и MaxHistory явно, версии 1–8 мигрируются (initial = самая старая доступная запись).
/// </summary>
public class InitialRelationIntegrityTests
{
    private static readonly ActionId Help = new(1);

    /// <summary>Два NPC с начальным отношением 1→2 liking=0.8 и событием, растящим liking.</summary>
    private static (SocialDynamicsEngine Engine, DeepGraph Graph) CreateStand()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Help, 0.9f);
        var engine = new SocialDynamicsEngine(graph, actions);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        engine.GetState(1).Appraisal.SetAttitude(1, 0.9f); // attitude к пациенту (себе)
        engine.SetInitialRelation(1, 2, new SocialRelation(liking: 0.8f, 0f, 0f, 0f));
        return (engine, graph);
    }

    private static void PushLikingUp(SocialDynamicsEngine engine, int updates)
    {
        for (int i = 0; i < updates; i++)
        {
            // Каждое восприятие — запись истории ребра 1→2 (обновление отношения к агенту 2).
            engine.Perceive(1, GameEvent.Occurred(agentId: 2, Help, patientId: 1), time: i + 1);
        }
    }

    [Fact]
    public void GetInitialRelation_SurvivesHistoryOverflow()
    {
        // Исходный симптом §3: после 1100 обновлений GetInitialRelation возвращал Liking=1.0
        // (самую старую запись вытесненного окна) вместо исходного 0.8.
        var (engine, graph) = CreateStand();

        PushLikingUp(engine, 1100);

        var edge = (HistoryEdge)graph.GetEdge<SocialRelation>(graph.GetNode(1)!, graph.GetNode(2)!)!;
        Assert.Equal(1024, edge.Count); // окно заполнено, старые записи вытеснены
        Assert.True(engine.GetCurrentRelation(1, 2)!.Liking > 0.95f); // sanity: liking вырос к 1

        var initial = engine.GetInitialRelation(1, 2);
        Assert.NotNull(initial);
        Assert.Equal(0.8f, initial!.Liking, precision: 5);

        // Самая старая запись ОКНА — не начальное значение (оно давно вытеснено).
        Assert.NotEqual(0.8f, ((SocialRelation)edge.History[0]).Liking, precision: 3);
    }

    [Fact]
    public void SetInitialRelation_AfterOverflow_StartsNewHistory()
    {
        var (engine, graph) = CreateStand();
        PushLikingUp(engine, 1100);

        engine.SetInitialRelation(1, 2, new SocialRelation(liking: 0.3f, 0f, 0f, 0f));

        var edge = (HistoryEdge)graph.GetEdge<SocialRelation>(graph.GetNode(1)!, graph.GetNode(2)!)!;
        Assert.Equal(1, edge.Count);
        Assert.Equal(0.3f, engine.GetInitialRelation(1, 2)!.Liking, precision: 5);
        Assert.Equal(0.3f, engine.GetCurrentRelation(1, 2)!.Liking, precision: 5);
    }

    [Fact]
    public void DerivedRelation_KeepsNeutralInitial()
    {
        // Ребро, рождённое динамикой (не SetInitialRelation): начальное значение — Neutral,
        // то, от которого вычисление стартовало (WriteDerivedRelation, ADR-011).
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Help, 0.9f);
        var engine = new SocialDynamicsEngine(graph, actions);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        engine.GetState(1).Appraisal.SetAttitude(1, 0.9f); // attitude к пациенту (себе)

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, Help, patientId: 1), time: 0f);

        var initial = engine.GetInitialRelation(1, 2);
        Assert.NotNull(initial);
        Assert.Equal(SocialRelation.Neutral, initial);
        Assert.True(engine.GetCurrentRelation(1, 2)!.Liking > 0f);
    }

    [Fact]
    public void Snapshot_V9_RoundTrip_PreservesInitialBeyondHistoryWindow()
    {
        var (engine, _) = CreateStand();
        PushLikingUp(engine, 1100);

        var snapshot = SnapshotMapper.Capture(engine);
        var edgeSnapshot = snapshot.Edges.Single(e => e.OwnerId == 1 && e.FromId == 1 && e.ToId == 2);
        Assert.True(edgeSnapshot.IsHistory);
        Assert.NotNull(edgeSnapshot.Initial);
        Assert.Equal(0.8f, ((SocialRelation)edgeSnapshot.Initial!).Liking, precision: 5);
        Assert.Equal(1024, edgeSnapshot.MaxHistory);
        Assert.Equal(1024, edgeSnapshot.Relationships.Count);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(snapshot)));

        Assert.Equal(0.8f, restored.Engine.GetInitialRelation(1, 2)!.Liking, precision: 5);
        var restoredEdge = (HistoryEdge)restored.Graph.GetEdge<SocialRelation>(
            restored.Graph.GetNode(1)!, restored.Graph.GetNode(2)!)!;
        Assert.Equal(1024, restoredEdge.Count);
        Assert.Equal(1024, restoredEdge.MaxHistory);
        // Текущее значение и весь оставшийся хвост истории сохранены.
        Assert.True(restored.Engine.GetCurrentRelation(1, 2)!
            .Matches(engine.GetCurrentRelation(1, 2)!));
    }

    [Fact]
    public void Snapshot_V9_RoundTrip_PreservesCustomMaxHistory()
    {
        // Нестандартный MaxHistory (> 1024) переживает round-trip без потери записей.
        var (engine, graph) = CreateStand();
        PushLikingUp(engine, 100);

        var snapshot = SnapshotMapper.Capture(engine);
        var widened = snapshot with
        {
            Edges = snapshot.Edges
                .Select(e => e.IsHistory ? e with { MaxHistory = 2048 } : e)
                .ToList(),
        };

        var restored = SnapshotMapper.Restore(widened);

        var edge = (HistoryEdge)restored.Graph.GetEdge<SocialRelation>(
            restored.Graph.GetNode(1)!, restored.Graph.GetNode(2)!)!;
        Assert.Equal(2048, edge.MaxHistory);
        Assert.Equal(101, edge.Count); // вся история на месте
        Assert.Equal(0.8f, restored.Engine.GetInitialRelation(1, 2)!.Liking, precision: 5);
    }

    [Fact]
    public void Snapshot_V8_MigratesInitialFromOldestHistoryRecord()
    {
        // Миграция версий 1–8: поля initial нет — начальное значение = самая старая
        // доступная запись истории, MaxHistory = 1024.
        const string json = """
        {
          "version": 8,
          "nodeIds": [1, 2],
          "edges": [
            {
              "ownerId": 1,
              "fromId": 1,
              "toId": 2,
              "isHistory": true,
              "relationships": [
                { "type": "SocialRelation", "liking": 0.8, "dominance": 0, "familiarity": 0, "solidarity": 0 },
                { "type": "SocialRelation", "liking": 0.6, "dominance": 0, "familiarity": 0, "solidarity": 0 }
              ]
            }
          ],
          "npcs": [],
          "actions": []
        }
        """;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json));

        var edge = (HistoryEdge)restored.Graph.GetEdge<SocialRelation>(
            restored.Graph.GetNode(1)!, restored.Graph.GetNode(2)!)!;
        Assert.Equal(1024, edge.MaxHistory);
        Assert.Equal(2, edge.Count);
        Assert.Equal(0.8f, restored.Engine.GetInitialRelation(1, 2)!.Liking, precision: 5);
        Assert.Equal(0.6f, restored.Engine.GetCurrentRelation(1, 2)!.Liking, precision: 5);
    }
}
