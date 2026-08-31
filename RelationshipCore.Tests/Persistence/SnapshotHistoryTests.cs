using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Persistence;

/// <summary>
/// Снапшот истории отношений (TASK_history_core.md, §5 «Снапшот»): round-trip с историей,
/// чтение старых файлов с isHistory=false, страж версии формата.
/// </summary>
public class SnapshotHistoryTests
{
    private const int Alice = 1;
    private const int Bob = 2;

    private static readonly ActionId Help = new(1);

    private static readonly SocialRelation Initial =
        new(liking: 0.5f, dominance: 0f, familiarity: 0.2f, solidarity: 0f);

    [Fact]
    public void RoundTrip_PreservesFullHistoryAndInitialRelation()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Help, 0.6f);
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(Alice);
        engine.RegisterNpc(Bob);
        graph.AddNode(new Node(Alice));
        graph.AddNode(new Node(Bob));

        engine.SetInitialRelation(Alice, Bob, Initial);
        for (int i = 0; i < 4; i++)
        {
            engine.Perceive(Alice, new GameEvent(Bob, Help, Alice, dc: 0.8f), time: i);
        }

        var before = (HistoryEdge)graph.GetEdge<SocialRelation>(graph.GetNode(Alice)!, graph.GetNode(Bob)!)!;
        Assert.Equal(5, before.Count);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine))));

        var after = restored.Graph.GetEdge<SocialRelation>(
            restored.Graph.GetNode(Alice)!, restored.Graph.GetNode(Bob)!);
        var afterHistory = Assert.IsType<HistoryEdge>(after); // isHistory == true
        Assert.Equal(5, afterHistory.Count);
        for (int i = 0; i < before.Count; i++)
        {
            Assert.True(before.History[i].Matches(afterHistory.History[i]),
                $"Запись {i} не совпала после round-trip.");
        }

        Assert.True(restored.Engine.GetInitialRelation(Alice, Bob)!.Matches(Initial));
        Assert.True(restored.Engine.GetCurrentRelation(Alice, Bob)!.Matches(before.Relationship));
    }

    [Fact]
    public void LegacySnapshot_WithIsHistoryFalse_StillRestores()
    {
        // Существующая фикстура формата: isHistory=false, единственный элемент в relationships.
        const string json = """
        {
          "version": 1,
          "nodeIds": [1, 2],
          "edges": [
            {
              "ownerId": 1,
              "fromId": 1,
              "toId": 2,
              "isHistory": false,
              "relationships": [
                { "type": "SocialRelation", "liking": 0.5, "dominance": 0, "familiarity": 0, "solidarity": 0 }
              ]
            }
          ],
          "npcs": [],
          "actions": []
        }
        """;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json));

        var edge = restored.Graph.GetEdge<SocialRelation>(
            restored.Graph.GetNode(Alice)!, restored.Graph.GetNode(Bob)!);
        Assert.NotNull(edge);
        Assert.Equal(0.5f, ((SocialRelation)edge!.Relationship).Liking);

        // Ребро без истории: единственное значение — одновременно начальное и текущее.
        Assert.Equal(0.5f, restored.Engine.GetInitialRelation(Alice, Bob)!.Liking);
        Assert.Equal(0.5f, restored.Engine.GetCurrentRelation(Alice, Bob)!.Liking);
    }

    [Fact]
    public void CurrentVersion_Remains7()
    {
        // Страж против самовольного поднятия версии формата снапшота (TASK_history_core.md, §2.2).
        Assert.Equal(7, SnapshotMapper.CurrentVersion);
    }
}
