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
    public void RoundTrip_MaxRumorsPerNpcZero_Works()
    {
        // C1 аудита: MaxRumorsPerNpc = 0 легален у движка (вытеснение каждой записи);
        // валидатор должен пропускать его, а не падать.
        var engine = CreateStand();
        engine.MaxRumorsPerNpc = 0;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine))));

        Assert.Equal(0, restored.Engine.MaxRumorsPerNpc);
    }

    [Fact]
    public void RoundTrip_InformationTransferWithZeroCertainty_Works()
    {
        // C2 аудита: у InformationTransfer в Certainty хранится конфиденциальность ∈ [0,1],
        // поэтому 0 (публичная информация) — валидное значение, а не ошибка.
        var engine = CreateStand();
        var step = new EventSnapshot(
            PerceiverId: 1, AgentId: 0, ActionId: 0, PatientId: 1, Dc: 0f, Time: 0f,
            Status: EventStatus.Occurred, Certainty: 0f, Kind: StepKind.InformationTransfer);
        var snapshot = SnapshotMapper.Capture(engine, new[] { step });

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(snapshot)));

        Assert.Single(restored.Events);
        Assert.Equal(StepKind.InformationTransfer, restored.Events[0].Kind);
        Assert.Equal(0f, restored.Events[0].Certainty);
    }

    [Fact]
    public void RoundTrip_ObjectPerceptionWithZeroCertainty_Works()
    {
        // C2 аудита: у ObjectPerception поле Certainty игнорируется, 0 — валидно.
        var engine = CreateStand();
        var step = new EventSnapshot(
            PerceiverId: 1, AgentId: 0, ActionId: 0, PatientId: 1, Dc: 0f, Time: 0f,
            Status: EventStatus.Occurred, Certainty: 0f, Kind: StepKind.ObjectPerception);
        var snapshot = SnapshotMapper.Capture(engine, new[] { step });

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(snapshot)));

        Assert.Single(restored.Events);
        Assert.Equal(StepKind.ObjectPerception, restored.Events[0].Kind);
    }

    [Theory]
    [InlineData(999, 1)]
    [InlineData(0, -1)]
    public void Deserialize_MaskWithOutOfRangeHiddenOrShown_Rejected(int hidden, int shown)
    {
        // C3 аудита: hidden/shown вне [0, EmotionVector.Count) — явная ошибка валидатора,
        // а не IndexOutOfRangeException позже в ExpressedEmotions. Поля проверяются независимо.
        string json = $$"""
        {
          "version": 11,
          "nodeIds": [1],
          "edges": [],
          "npcs": [
            {
              "entityId": 1, "extraversion": 0, "neuroticism": 0,
              "emotions": [0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0],
              "lastUpdateTime": 0, "attitudes": [], "praises": [],
              "expressionFilter": { "kind": "mask", "hidden": {{hidden}}, "shown": {{shown}}, "intensity": 0.5 }
            }
          ],
          "actions": []
        }
        """;

        Assert.Throws<System.IO.InvalidDataException>(() => SnapshotJson.Deserialize(json));
    }

    [Theory]
    [InlineData(99, 0)]
    [InlineData(0, 99)]
    public void Deserialize_UnknownStepKindOrStatus_Rejected(int kind, int status)
    {
        // C3 аудита: неизвестные kind и status независимо дают явную ошибку, а не молчаливый приём.
        string json = $$"""
        {
          "version": 11,
          "nodeIds": [],
          "edges": [],
          "npcs": [],
          "actions": [],
          "events": [
            { "perceiverId": 1, "agentId": 1, "actionId": 1, "patientId": 1, "dc": 1, "time": 0, "status": {{status}}, "certainty": 1, "kind": {{kind}} }
          ]
        }
        """;

        Assert.Throws<System.IO.InvalidDataException>(() => SnapshotJson.Deserialize(json));
    }

    [Fact]
    public void RoundTrip_EventKindOrder_DoesNotDependOnInputOrder()
    {
        var eventStep = BaseEventStep();
        AssertEventOrderIndependent(eventStep, eventStep with { Kind = StepKind.ObjectPerception });
    }

    [Fact]
    public void RoundTrip_EventStatusOrder_DoesNotDependOnInputOrder()
    {
        // Occurred и Prospective(certainty=1) оба нормализуются в Dc=1.
        AssertEventOrderIndependent(
            BaseEventStep() with { Certainty = 0.5f },
            BaseEventStep() with { Status = EventStatus.Prospective });
    }

    [Fact]
    public void RoundTrip_EventCertaintyOrder_DoesNotDependOnInputOrder()
    {
        // У Occurred любое certainty нормализуется в Dc=1.
        AssertEventOrderIndependent(
            BaseEventStep() with { Certainty = 0.25f },
            BaseEventStep() with { Certainty = 0.75f });
    }

    private static EventSnapshot BaseEventStep() => new(
        PerceiverId: 1, AgentId: 0, ActionId: 0, PatientId: 1, Dc: 0f, Time: 0f,
        Status: EventStatus.Occurred, Certainty: 1f, Kind: StepKind.Event);

    private static void AssertEventOrderIndependent(EventSnapshot first, EventSnapshot second)
    {
        // C11 аудита: Kind/Status/Certainty входят в ключ сортировки, поэтому шаги с
        // одинаковыми участниками, временем и Dc сериализуются детерминированно.
        var engine = CreateStand();
        var forward = SnapshotMapper.Capture(engine, new[] { first, second });
        var reverse = SnapshotMapper.Capture(engine, new[] { second, first });

        Assert.Equal(SnapshotJson.Serialize(forward), SnapshotJson.Serialize(reverse));
        var restoredForward = SnapshotMapper.Restore(forward);
        var restoredReverse = SnapshotMapper.Restore(reverse);
        Assert.Equal(restoredForward.Events, restoredReverse.Events);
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
