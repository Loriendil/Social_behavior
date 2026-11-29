using System.IO;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Persistence;

/// <summary>
/// Снапшот этапа B (TASK_stageB_core_attraction_rev1.md, §5): шаг ObjectPerception переживает
/// save/load в версии 10; файлы версий 1–9 с таким шагом отклоняются версионными воротами
/// (InvalidDataException, по образцу ворот kind версии 5); фикстуры старых версий читаются
/// после подъёма CurrentVersion.
/// </summary>
public class ObjectPerceptionSnapshotTests
{
    /// <summary>Минимальный движок со стендом этапа B: NPC 1, объект 100, attitude +0.8.</summary>
    private static SocialDynamicsEngine CreateStand()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        graph.AddNode(new Node(1));
        engine.RegisterNpc(1);
        graph.AddNode(new Node(100));
        engine.GetState(1).Appraisal.SetAttitude(100, 0.80f);
        return engine;
    }

    [Fact]
    public void Snapshot_ObjectPerceptionStep_RoundTripsAtCurrentVersion()
    {
        // Тест переименован из Snapshot_ObjectPerceptionStep_RoundTripsAtVersion10 по
        // TASK_cleanup_pre_stageC_rev1.md: текущая версия — 11 (maxRumorsPerNpc/expressionFilter).
        var engine = CreateStand();
        var step = new EventSnapshot(
            PerceiverId: 1, AgentId: 0, ActionId: 0, PatientId: 100, Dc: 1f, Time: 0f,
            Status: EventStatus.Occurred, Certainty: 1f, Kind: StepKind.ObjectPerception);

        var snapshot = SnapshotMapper.Capture(engine, new[] { step });

        Assert.Equal(SnapshotMapper.CurrentVersion, snapshot.Version);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(snapshot)));

        var restoredStep = Assert.Single(restored.Events!);
        Assert.Equal(StepKind.ObjectPerception, restoredStep.Kind);
        Assert.Equal(1, restoredStep.PerceiverId);
        Assert.Equal(100, restoredStep.PatientId);

        // Поведенческая эквивалентность: восстановленный движок выполняет шаг встречи.
        restored.Engine.PerceiveObject(1, 100, 0f);
        Assert.Equal(0.80f, restored.Engine.GetState(1).Emotions[EmotionKind.Appreciation], precision: 4);
    }

    [Fact]
    public void Deserialize_ObjectPerceptionInV9_RejectedAsVersionGateViolation()
    {
        // Ворота этапа B (ADR-018): шаг ObjectPerception появился в версии 10 — файл версии 9
        // с таким шагом противоречит своей версии и отклоняется, а не читается молча
        // (kind сериализуется числом: 3 = ObjectPerception).
        const string json = """
        {
          "version": 9,
          "nodeIds": [1],
          "edges": [],
          "npcs": [],
          "actions": [],
          "events": [
            { "perceiverId": 1, "agentId": 0, "actionId": 0, "patientId": 100, "dc": 1, "time": 0, "status": 0, "certainty": 1, "kind": 3 }
          ]
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("ObjectPerception", ex.Message);
        Assert.Contains("версии 10", ex.Message);
    }

    [Fact]
    public void Deserialize_ObjectPerceptionInV10_Accepted()
    {
        // Тот же шаг в корректной версии 10 читается (ворота не избыточны).
        const string json = """
        {
          "version": 10,
          "nodeIds": [1, 100],
          "edges": [],
          "npcs": [],
          "actions": [],
          "events": [
            { "perceiverId": 1, "agentId": 0, "actionId": 0, "patientId": 100, "dc": 1, "time": 0, "status": 0, "certainty": 1, "kind": 3 }
          ]
        }
        """;

        var snapshot = SnapshotJson.Deserialize(json);
        var restored = SnapshotMapper.Restore(snapshot);
        Assert.Equal(StepKind.ObjectPerception, Assert.Single(restored.Events!).Kind);
    }

    [Fact]
    public void Deserialize_LegacyFixtures_StillReadableAfterVersion10Bump()
    {
        // Фикстуры версий 1–9 (в репозитории — v2/v5/v6) читаются после подъёма CurrentVersion
        // до 10: ворота этапа B касаются только шагов ObjectPerception и старые файлы не задевают.
        foreach (var name in new[] { "snapshot_v2.json", "snapshot_v5.json", "snapshot_v6.json" })
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Persistence", "Fixtures", name);
            Assert.True(File.Exists(path), $"фикстура {name} отсутствует");

            var snapshot = SnapshotJson.DeserializeFromFile(path);
            var restored = SnapshotMapper.Restore(snapshot);
            Assert.NotNull(restored.Engine);
        }
    }
}
