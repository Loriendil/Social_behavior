using System.Globalization;
using System.IO;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Persistence;

/// <summary>
/// Снапшот v12 (TASK_GLM_stageC_fortunes_rev1.md §7.2, §8.2): merits и контекстные
/// переопределения шага переживают round-trip; ворота v1–v11, дубли/диапазоны/спец-id
/// отклоняются; сортировка событий детерминирована по новым полям; источник
/// желательности передаётся в Restore и не сериализуется.
/// </summary>
public class FortunesSnapshotTests
{
    private static SocialDynamicsEngine CreateEngineWithMerit()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        engine.GetState(1).Appraisal.SetMerit(2, 0.7f);
        engine.GetState(1).Appraisal.SetMerit(1, -0.3f);
        return engine;
    }

    private static EventSnapshot OverrideStep(float? deservingness, float? presumed) => new(
        PerceiverId: 1, AgentId: 3, ActionId: 1, PatientId: 2, Dc: 1f, Time: 0f,
        Status: EventStatus.Occurred, Certainty: 1f, Kind: StepKind.Event,
        Deservingness: deservingness, PresumedDesirabilityForOther: presumed);

    [Fact]
    public void RoundTrip_MeritsAndOverrides_PreservedAtV12()
    {
        var engine = CreateEngineWithMerit();
        var step = OverrideStep(-0.6f, 0.8f);

        var snapshot = SnapshotMapper.Capture(engine, new[] { step });

        // Версия поднята до 14 подэтапом S2 (roles/roleExpectations/activeAgentRole, ADR-021).
        Assert.Equal(14, snapshot.Version);
        var merits = Assert.Single(snapshot.Npcs, n => n.EntityId == 1).Merits;
        Assert.NotNull(merits);
        Assert.Equal(2, merits!.Count);
        // Сортировка по targetEntityId: (1, −0.3), (2, +0.7).
        Assert.Equal(1, merits[0].TargetEntityId);
        Assert.Equal(-0.3f, merits[0].Value, precision: 5);
        Assert.Equal(2, merits[1].TargetEntityId);
        Assert.Equal(0.7f, merits[1].Value, precision: 5);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(snapshot)));

        // Merits восстановлены без потерь: Deservingness фонового события считается из них.
        var restoredState = restored.Engine.GetState(1);
        Assert.Equal(0.7f, restoredState.Appraisal.GetMerit(2), precision: 5);
        Assert.Equal(-0.3f, restoredState.Appraisal.GetMerit(1), precision: 5);

        // Override шага пережил round-trip.
        var restoredStep = Assert.Single(restored.Events!);
        Assert.Equal(-0.6f, restoredStep.Deservingness);
        Assert.Equal(0.8f, restoredStep.PresumedDesirabilityForOther);

        // Поведенческая эквивалентность: событие о беде NPC 2 при фоновом Merit +0.7
        // даёт SorryFor = √(0.7·0.8) = 0.748331 — фоновая заслуженность реально работает.
        var suffer = new ActionId(1);
        restored.Actions.SetEffect(suffer, -0.8f);
        restored.Engine.Perceive(1, GameEvent.Occurred(3, suffer, 2), 0f);
        Assert.Equal(0.748331f, restored.Engine.GetState(1).Emotions[EmotionKind.SorryFor], precision: 5);
    }

    [Fact]
    public void RoundTrip_WithoutMerits_NullSectionNotRequired()
    {
        // Движок без merits сериализует пустой список (снапшот v12 требует структуру, но
        // не наличие записей); v1–v11 читаются с пустыми merits — см. ворота ниже.
        var engine = new SocialDynamicsEngine(new DeepGraph(), new ActionDictionary());
        engine.RegisterNpc(1);

        var snapshot = SnapshotMapper.Capture(engine);

        var merits = Assert.Single(snapshot.Npcs).Merits;
        Assert.Empty(merits!);

        var restored = SnapshotMapper.Restore(snapshot);
        Assert.Equal(0f, restored.Engine.GetState(1).Appraisal.GetMerit(2));
    }

    [Fact]
    public void Restore_WithCustomDesirabilitySource_EngineUsesIt()
    {
        // Источник — исполняемый сервис: в снапшот не пишется, передаётся параметром Restore.
        var engine = CreateEngineWithMerit();
        var snapshot = SnapshotMapper.Capture(engine);
        var json = SnapshotJson.Serialize(snapshot);
        var custom = new ConstantDesirabilitySource();

        var restoredDefault = SnapshotMapper.Restore(SnapshotJson.Deserialize(json));
        Assert.Equal(EngineDesirabilitySource.Default, restoredDefault.Engine.DesirabilitySource);

        var restoredCustom = SnapshotMapper.Restore(SnapshotJson.Deserialize(json), custom);
        Assert.Same(custom, restoredCustom.Engine.DesirabilitySource);

        // Поведение следует источнику: постоянный Well-being вместо стандартной модели.
        var suffer = new ActionId(1);
        restoredCustom.Actions.SetEffect(suffer, -0.8f);
        restoredCustom.Graph.AddNode(new Node(3));
        restoredCustom.Engine.RegisterNpc(3);
        restoredCustom.Engine.Perceive(1, GameEvent.Occurred(3, suffer, 2), 0f);
        Assert.Equal(0.9f, restoredCustom.Engine.GetState(1).Emotions[EmotionKind.Joy], precision: 5);
    }

    [Fact]
    public void Deserialize_MeritsInV11_RejectedAsVersionGateViolation()
    {
        const string json = """
        {
          "version": 11,
          "nodeIds": [1],
          "edges": [],
          "npcs": [
            {
              "entityId": 1, "extraversion": 0, "neuroticism": 0,
              "emotions": [0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0],
              "lastUpdateTime": 0, "attitudes": [], "praises": [],
              "merits": [ { "targetEntityId": 2, "value": 0.7 } ]
            }
          ],
          "actions": []
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("merits", ex.Message);
        Assert.Contains("версии 12", ex.Message);
    }

    [Fact]
    public void Deserialize_EventOverridesInV11_RejectedAsVersionGateViolation()
    {
        const string json = """
        {
          "version": 11,
          "nodeIds": [1],
          "edges": [],
          "npcs": [],
          "actions": [],
          "events": [
            { "perceiverId": 1, "agentId": 3, "actionId": 1, "patientId": 2, "dc": 1, "time": 0,
              "status": 0, "certainty": 1, "kind": 0, "deservingness": -0.6 }
          ]
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("deservingness", ex.Message);
        Assert.Contains("версии 12", ex.Message);
    }

    [Fact]
    public void Deserialize_OverridesAtNonEventStep_Rejected()
    {
        // Переопределения допустимы только у StepKind.Event — и в SnapshotValidator,
        // и (сессионно) в ValidateEvents: данные не исчезают молча.
        const string json = """
        {
          "version": 12,
          "nodeIds": [1],
          "edges": [],
          "npcs": [],
          "actions": [],
          "events": [
            { "perceiverId": 1, "agentId": 0, "actionId": 0, "patientId": 2, "dc": 1, "time": 0,
              "status": 0, "certainty": 1, "kind": 1, "deservingness": 0.5 }
          ]
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("только у шага Event", ex.Message);
    }

    [Fact]
    public void Deserialize_MeritViolations_Rejected()
    {
        // Дубли targetEntityId, значение вне [-1,1] и служебный идентификатор как цель.
        const string duplicate = """
        {
          "version": 12,
          "nodeIds": [1],
          "edges": [],
          "npcs": [
            {
              "entityId": 1, "extraversion": 0, "neuroticism": 0,
              "emotions": [0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0],
              "lastUpdateTime": 0, "attitudes": [], "praises": [],
              "merits": [ { "targetEntityId": 2, "value": 0.5 }, { "targetEntityId": 2, "value": -0.5 } ]
            }
          ],
          "actions": []
        }
        """;
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(duplicate));
        Assert.Contains("дублирующийся", ex.Message);

        const string outOfRange = """
        {
          "version": 12,
          "nodeIds": [1],
          "edges": [],
          "npcs": [
            {
              "entityId": 1, "extraversion": 0, "neuroticism": 0,
              "emotions": [0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0],
              "lastUpdateTime": 0, "attitudes": [], "praises": [],
              "merits": [ { "targetEntityId": 2, "value": 1.5 } ]
            }
          ],
          "actions": []
        }
        """;
        ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(outOfRange));
        Assert.Contains("вне [-1,1]", ex.Message);

        string sentinel = """
        {
          "version": 12,
          "nodeIds": [1],
          "edges": [],
          "npcs": [
            {
              "entityId": 1, "extraversion": 0, "neuroticism": 0,
              "emotions": [0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0],
              "lastUpdateTime": 0, "attitudes": [], "praises": [],
              "merits": [ { "targetEntityId": SENTINEL, "value": 0.5 } ]
            }
          ],
          "actions": []
        }
        """.Replace("SENTINEL", GameEvent.NoAgent.ToString(CultureInfo.InvariantCulture));
        ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(sentinel));
        Assert.Contains("NoAgent/UnknownAgent", ex.Message);
    }

    [Fact]
    public void Restore_NonFiniteMerit_Rejected()
    {
        // NaN через JSON не прочитать — снапшот строится в коде; Restore валидирует сам.
        var emotions = new float[EmotionVector.Count];
        var snapshot = new SimulationSnapshot(
            12,
            new[] { 1 },
            Array.Empty<EdgeSnapshot>(),
            new[]
            {
                new NpcSnapshot(1, 0f, 0f, emotions, 0f,
                    Array.Empty<AttitudeSnapshot>(), Array.Empty<PraiseSnapshot>(), null,
                    Merits: new[] { new MeritSnapshot(2, float.NaN) }),
            },
            Array.Empty<ActionSnapshot>(),
            null);

        Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
    }

    [Fact]
    public void Capture_EventSorting_DeterministicByOverrides()
    {
        // События, различающиеся ТОЛЬКО новым полем, получают стабильный порядок
        // независимо от порядка ввода (ключ детерминизма C11 замкнут этапом C).
        var engine = new SocialDynamicsEngine(new DeepGraph(), new ActionDictionary());
        engine.RegisterNpc(1);
        var first = OverrideStep(-0.6f, null);
        var second = OverrideStep(0.6f, null);

        var direct = SnapshotMapper.Capture(engine, new[] { first, second }).Events!;
        var reversed = SnapshotMapper.Capture(engine, new[] { second, first }).Events!;

        Assert.Equal(direct.Select(e => e.Deservingness), reversed.Select(e => e.Deservingness));
        Assert.Equal(-0.6f, direct[0].Deservingness);
        Assert.Equal(0.6f, direct[1].Deservingness);

        // То же для PresumedDesirabilityForOther.
        var third = OverrideStep(null, -0.8f);
        var fourth = OverrideStep(null, 0.8f);
        var directOther = SnapshotMapper.Capture(engine, new[] { third, fourth }).Events!;
        var reversedOther = SnapshotMapper.Capture(engine, new[] { fourth, third }).Events!;
        Assert.Equal(directOther.Select(e => e.PresumedDesirabilityForOther), reversedOther.Select(e => e.PresumedDesirabilityForOther));
        Assert.Equal(-0.8f, directOther[0].PresumedDesirabilityForOther);
    }

    [Fact]
    public void Restore_MeritToNonNpc_RejectedInsteadOfDisappearingInUi()
    {
        // Цель Merit обязана быть зарегистрированным NPC: иначе WPF отфильтрует запись
        // при первом reset-прогоне, и данные исчезнут молча.
        var snapshot = new SimulationSnapshot(
            12,
            new[] { 1, 100 },
            Array.Empty<EdgeSnapshot>(),
            new[]
            {
                new NpcSnapshot(1, 0f, 0f, new float[EmotionVector.Count], 0f,
                    Array.Empty<AttitudeSnapshot>(), Array.Empty<PraiseSnapshot>(), null,
                    Merits: new[] { new MeritSnapshot(100, 0.7f) }),
            },
            Array.Empty<ActionSnapshot>(),
            null);

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
        Assert.Contains("Merit", ex.Message);
        Assert.Contains("100", ex.Message);
    }

    [Fact]
    public void Deserialize_LegacyFixtures_StillReadableAfterVersion12Bump()
    {
        // Фикстуры старых версий читаются после подъёма CurrentVersion до 12: ворота
        // этапа C касаются только merits/override и старых файлов не задевают.
        foreach (var name in new[] { "snapshot_v2.json", "snapshot_v5.json", "snapshot_v6.json" })
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Persistence", "Fixtures", name);
            Assert.True(File.Exists(path), $"фикстура {name} отсутствует");

            var snapshot = SnapshotJson.DeserializeFromFile(path);
            var restored = SnapshotMapper.Restore(snapshot);
            Assert.NotNull(restored.Engine);
        }
    }

    private sealed class ConstantDesirabilitySource : IDesirabilitySource
    {
        public DesirabilityAssessment Evaluate(in DesirabilityContext context) =>
            new(wellBeingPositive: 0.9f, 0f, 0f, 0f, 0f, hasFortunesOfOthers: false);
    }
}
