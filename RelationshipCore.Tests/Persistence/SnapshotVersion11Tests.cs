using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Persistence;

/// <summary>
/// Снапшот v11 (TASK_cleanup_pre_stageC_rev1.md, §2.3): лимит слухов движка
/// (MaxRumorsPerNpc) и фильтр выражения NPC (Suppress/Mask) сохраняются и
/// восстанавливаются; нестандартный фильтр при Capture — понятная ошибка;
/// поля в файле версии &lt; 11 — явный отказ (ворота §10.8).
/// </summary>
public class SnapshotVersion11Tests
{
    private static SocialDynamicsEngine CreateStand()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        graph.AddNode(new Node(1));
        var state = engine.RegisterNpc(1);
        state.Appraisal.SetAttitude(1, 0.8f);
        return engine;
    }

    [Fact]
    public void RoundTrip_PreservesMaxRumorsPerNpc()
    {
        var engine = CreateStand();
        engine.MaxRumorsPerNpc = 7;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine))));

        Assert.Equal(7, restored.Engine.MaxRumorsPerNpc);
    }

    [Fact]
    public void Restore_AbsentMaxRumorsPerNpc_UsesDefault()
    {
        var engine = CreateStand();
        engine.MaxRumorsPerNpc = 7;
        var snapshot = SnapshotMapper.Capture(engine) with { MaxRumorsPerNpc = null };

        var restored = SnapshotMapper.Restore(snapshot);

        Assert.Equal(256, restored.Engine.MaxRumorsPerNpc);
    }

    [Fact]
    public void RoundTrip_PreservesSuppressFilter()
    {
        var engine = CreateStand();
        engine.GetState(1).ExpressionFilter = ExpressionFilters.Suppress(EmotionKind.Fear, EmotionKind.Hope);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine))));

        var filter = Assert.IsType<SuppressExpressionFilter>(restored.Engine.GetState(1).ExpressionFilter);
        Assert.Equal(new[] { EmotionKind.Fear, EmotionKind.Hope }, filter.Kinds);
        // Поведенческая проверка: скрытие работает после восстановления.
        var emotions = EmotionVector.Single(EmotionKind.Fear, 0.8f);
        Assert.Equal(0f, filter.Apply(emotions)[EmotionKind.Fear]);
    }

    [Fact]
    public void RoundTrip_PreservesMaskFilter()
    {
        var engine = CreateStand();
        engine.GetState(1).ExpressionFilter = ExpressionFilters.Mask(EmotionKind.Fear, EmotionKind.Joy, 0.9f);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine))));

        var filter = Assert.IsType<MaskExpressionFilter>(restored.Engine.GetState(1).ExpressionFilter);
        Assert.Equal(EmotionKind.Fear, filter.Hidden);
        Assert.Equal(EmotionKind.Joy, filter.Shown);
        Assert.Equal(0.9f, filter.Intensity, precision: 5);

        var emotions = EmotionVector.Single(EmotionKind.Fear, 0.8f);
        var masked = filter.Apply(emotions);
        Assert.Equal(0f, masked[EmotionKind.Fear]);
        Assert.Equal(0.9f, masked[EmotionKind.Joy], precision: 5);
    }

    [Fact]
    public void Capture_CustomExpressionFilter_ThrowsClearly()
    {
        var engine = CreateStand();
        engine.GetState(1).ExpressionFilter = new CustomFilter();

        var ex = Assert.Throws<InvalidOperationException>(() => SnapshotMapper.Capture(engine));
        Assert.Contains("CustomFilter", ex.Message);
    }

    [Fact]
    public void Deserialize_ExpressionFilterInV10_Rejected()
    {
        const string json = """
        {
          "version": 10,
          "nodeIds": [1],
          "edges": [],
          "npcs": [
            {
              "entityId": 1, "extraversion": 0, "neuroticism": 0,
              "emotions": [0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0],
              "lastUpdateTime": 0, "attitudes": [], "praises": [],
              "expressionFilter": { "kind": "suppress", "kinds": [4] }
            }
          ],
          "actions": []
        }
        """;

        Assert.Throws<System.IO.InvalidDataException>(() => SnapshotJson.Deserialize(json));
    }

    [Fact]
    public void Deserialize_MaxRumorsPerNpcInV10_Rejected()
    {
        const string json = """
        {
          "version": 10,
          "nodeIds": [],
          "edges": [],
          "npcs": [],
          "actions": [],
          "maxRumorsPerNpc": 7
        }
        """;

        Assert.Throws<System.IO.InvalidDataException>(() => SnapshotJson.Deserialize(json));
    }

    private sealed class CustomFilter : ExpressionFilter
    {
        public override EmotionVector Apply(EmotionVector emotions) => emotions;
    }
}
