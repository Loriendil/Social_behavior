using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Persistence;

/// <summary>
/// Версии 6-8 формата снапшота (24 эмоции): round-trip и обратная совместимость
/// с фикстурами версий 2, 5 и 6. Фикстуры лежат файлами в Persistence/Fixtures и написаны
/// вручную — генерировать их текущим кодом нельзя, иначе тест перестанет что-либо проверять.
/// </summary>
public class SnapshotEmotionVectorTests
{
    private static string FixturePath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Persistence", "Fixtures", name);

    [Fact]
    public void RoundTrip_CurrentVersion_RestoresAll24EmotionValues()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        graph.AddNode(new Node(1));
        var state = engine.RegisterNpc(1, new Personality(0.2f, 0.7f));

        // Все 24 компоненты различимы: 0.01, 0.02, ..., 0.24.
        var builder = new EmotionVector.Builder();
        foreach (EmotionKind kind in EmotionVector.AllKinds)
        {
            builder.Set(kind, 0.01f * ((int)kind + 1));
        }

        state.Emotions = builder.Build();

        var snapshot = SnapshotMapper.Capture(engine);
        Assert.Equal(SnapshotMapper.CurrentVersion, snapshot.Version);
        // Тест переименован из RoundTrip_Version8_... по §9 TASK_implementation_state_integrity_rev1.md,
        // из RoundTrip_Version9_... по этапу B (ворота ObjectPerception, ADR-018), из
        // RoundTrip_Version10_... по TASK_cleanup_pre_stageC_rev1.md (v11,
        // maxRumorsPerNpc/expressionFilter NPC), из RoundTrip_Version11_... по этапу C
        // (v12, merits и контекстные переопределения шага, ADR-019) и из
        // RoundTrip_Version12_... по подэтапу S1 (v13, сериализатор MembershipBelief,
        // ADR-020).
        Assert.Equal(SnapshotMapper.CurrentVersion, snapshot.Version);
        var npcSnapshot = Assert.Single(snapshot.Npcs);
        Assert.Equal(EmotionVector.Count, npcSnapshot.Emotions.Count);

        var json = SnapshotJson.Serialize(snapshot);
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json));

        var restoredEmotions = restored.Engine.GetState(1).Emotions;
        foreach (EmotionKind kind in EmotionVector.AllKinds)
        {
            Assert.Equal(0.01f * ((int)kind + 1), restoredEmotions[kind], precision: 5);
        }
    }

    [Fact]
    public void Fixture_V2_ReadsTenEmotionsIntoCorrectKinds()
    {
        var restored = SnapshotMapper.Restore(SnapshotJson.DeserializeFromFile(FixturePath("snapshot_v2.json")));

        var state = restored.Engine.GetState(1);
        var emotions = state.Emotions;

        // Индексы 0..9 восстановлены по позиции; 7 -> SelfReproach, 9 -> Reproach.
        Assert.Equal(0.1f, emotions[EmotionKind.Joy], precision: 5);
        Assert.Equal(0.7f, emotions[EmotionKind.Pride], precision: 5);
        Assert.Equal(0.75f, emotions[EmotionKind.SelfReproach], precision: 5);
        Assert.Equal(0.8f, emotions[EmotionKind.Admiration], precision: 5);
        Assert.Equal(0.85f, emotions[EmotionKind.Reproach], precision: 5);

        // Индексы 10..23 добраны нулями.
        for (int i = 10; i < EmotionVector.Count; i++)
        {
            Assert.Equal(0f, emotions[(EmotionKind)i], precision: 5);
        }

        AssertRestOfStateIdentical(restored);
    }

    [Fact]
    public void Fixture_V5_ReadsTenEmotionsAndPreservesRounds3And4Fields()
    {
        var restored = SnapshotMapper.Restore(SnapshotJson.DeserializeFromFile(FixturePath("snapshot_v5.json")));

        var state = restored.Engine.GetState(1);
        var emotions = state.Emotions;

        Assert.Equal(0.75f, emotions[EmotionKind.SelfReproach], precision: 5);
        Assert.Equal(0.85f, emotions[EmotionKind.Reproach], precision: 5);
        for (int i = 10; i < EmotionVector.Count; i++)
        {
            Assert.Equal(0f, emotions[(EmotionKind)i], precision: 5);
        }

        // Раунд 3: thresholds сохранены.
        Assert.Equal(0.25f, restored.Engine.Thresholds.Activation, precision: 5);
        Assert.Equal(0.75f, restored.Engine.Thresholds.Saturation, precision: 5);

        // Раунды 4-5: status/certainty/kind событий сохранены как есть (без нормализации).
        Assert.Equal(2, restored.Events.Count);
        var occurred = restored.Events[0];
        Assert.Equal(EventStatus.Occurred, occurred.Status);
        Assert.Equal(1f, occurred.Certainty, precision: 5);
        Assert.Equal(StepKind.Event, occurred.Kind);
        var prospective = restored.Events[1];
        Assert.Equal(EventStatus.Prospective, prospective.Status);
        Assert.Equal(0.5f, prospective.Certainty, precision: 5);
        Assert.Equal(StepKind.Observation, prospective.Kind);
        Assert.Equal(0.5f, prospective.Dc, precision: 5);

        AssertRestOfStateIdentical(restored);
    }

    [Fact]
    public void Fixture_V6_StillReadable()
    {
        // R6-A1: формат версии 6 (24 эмоции, rumors — только принятые слухи) читается без изменений.
        var restored = SnapshotMapper.Restore(SnapshotJson.DeserializeFromFile(FixturePath("snapshot_v6.json")));

        var state = restored.Engine.GetState(1);
        var emotions = state.Emotions;

        // Все 24 компоненты восстановлены по позиции (7 -> SelfReproach, 9 -> Reproach).
        Assert.Equal(0.1f, emotions[EmotionKind.Joy], precision: 5);
        Assert.Equal(0.75f, emotions[EmotionKind.SelfReproach], precision: 5);
        Assert.Equal(0.85f, emotions[EmotionKind.Reproach], precision: 5);
        for (int i = 10; i < EmotionVector.Count; i++)
        {
            Assert.Equal(0.01f * (i + 1), emotions[(EmotionKind)i], precision: 5);
        }

        AssertRestOfStateIdentical(restored);
    }

    [Fact]
    public void Version15_IsRejectedWithPreviousMessage()
    {
        // Тест переименован из Version9_IsRejectedWithPreviousMessage по §9
        // TASK_implementation_state_integrity_rev1.md, из Version10_... по этапу B
        // (ворота ObjectPerception, ADR-018), из Version11_... по
        // TASK_cleanup_pre_stageC_rev1.md (текущая версия 11) и из Version12_... по
        // этапу C (текущая версия 12 — merits и контекстные переопределения шага,
        // ADR-019), из Version13_... по подэтапу S1 (текущая версия 13 — сериализатор
        // MembershipBelief и миграция, ADR-020) и из Version14_... по подэтапу S2
        // (текущая версия 14 — roles/roleExpectations/activeAgentRole, ADR-021):
        // первая неподдерживаемая — 15.
        const string json = """
        {
          "version": 15,
          "nodeIds": [],
          "edges": [],
          "npcs": [],
          "actions": []
        }
        """;

        var ex = Assert.Throws<NotSupportedException>(() => SnapshotJson.Deserialize(json));
        Assert.Equal("Версия снапшота 15 не поддерживается. Поддерживаемые версии: 1..14.", ex.Message);
    }

    /// <summary>Проверяет, что состояние вне массива эмоций восстановлено идентично фикстуре.</summary>
    private static void AssertRestOfStateIdentical(SnapshotRestored restored)
    {
        var state = restored.Engine.GetState(1);
        Assert.Equal(0.2f, state.Personality.Extraversion, precision: 5);
        Assert.Equal(0.7f, state.Personality.Neuroticism, precision: 5);
        Assert.Equal(1.5f, state.LastUpdateTime, precision: 5);
        Assert.Equal(0.5f, state.Appraisal.GetAttitude(2), precision: 5);
        Assert.Equal(-0.4f, state.Appraisal.GetPraise(new ActionId(1)), precision: 5);

        Assert.Equal(-0.8f, restored.Actions.GetEffect(new ActionId(1)), precision: 5);

        var edge = restored.Graph.GetEdge<SocialRelation>(restored.Graph.GetNode(1)!, restored.Graph.GetNode(2)!);
        Assert.NotNull(edge);
        var relation = (SocialRelation)edge!.Relationship;
        Assert.Equal(0.5f, relation.Liking, precision: 5);
        Assert.Equal(-0.2f, relation.Dominance, precision: 5);
        Assert.Equal(0.1f, relation.Familiarity, precision: 5);
        Assert.Equal(0.3f, relation.Solidarity, precision: 5);

        var rumor = Assert.Single(restored.Engine.RumorsOf(2));
        Assert.Equal(0.8f, rumor.Certainty, precision: 5);
        Assert.Equal(1, rumor.SourceId);
        Assert.Equal(0.9f, ((SocialRelation)rumor.Relationship).Liking, precision: 5);
    }
}
