using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Persistence;

/// <summary>
/// Снапшот v8 (ADR-016): покомпонентная причина эмоции сериализуется (пункт C аудита);
/// версии 1–7 читаются как «все причины неизвестны».
/// </summary>
public class SnapshotEmotionCausesTests
{
    private static SocialDynamicsEngine CreateEngineWithCauses()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var harm = new ActionId(1);
        var gift = new ActionId(2);
        actions.SetEffect(harm, -0.8f);
        actions.SetEffect(gift, 0.8f);
        var engine = new SocialDynamicsEngine(graph, actions);
        for (int id = 1; id <= 3; id++)
        {
            engine.RegisterNpc(id);
            graph.AddNode(new Node(id));
            engine.GetState(id).Appraisal.SetAttitude(id, 0.9f);
        }

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, harm, patientId: 1), time: 0f);
        engine.Perceive(1, GameEvent.Occurred(agentId: 3, gift, patientId: 1), time: 0f);
        return engine;
    }

    [Fact]
    public void RoundTrip_PreservesEmotionCauses()
    {
        // Пункт C аудита: причина эмоции переживает сохранение и восстановление.
        // Тест переименован из RoundTrip_V8_PreservesEmotionCauses по §9
        // TASK_implementation_state_integrity_rev1.md: текущая версия формата — 9.
        var engine = CreateEngineWithCauses();
        Assert.Equal(2, engine.GetState(1).CauseOf(EmotionKind.Distress));
        Assert.Equal(3, engine.GetState(1).CauseOf(EmotionKind.Joy));

        var snapshot = SnapshotMapper.Capture(engine);
        Assert.Equal(SnapshotMapper.CurrentVersion, snapshot.Version);
        var npc = snapshot.Npcs.Single(n => n.EntityId == 1);
        Assert.NotNull(npc.EmotionCauses);
        Assert.Equal(EmotionVector.Count, npc.EmotionCauses!.Count);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(snapshot)));

        var state = restored.Engine.GetState(1);
        Assert.Equal(2, state.CauseOf(EmotionKind.Distress));
        Assert.Equal(3, state.CauseOf(EmotionKind.Joy));
        Assert.Null(state.CauseOf(EmotionKind.Fear));
        Assert.Null(state.CauseOf(EmotionKind.Hope));
    }

    [Fact]
    public void Restore_V7Snapshot_AllCausesUnknown()
    {
        // Версия 7 без массива причин читается как «все причины неизвестны», не ломается.
        var engine = CreateEngineWithCauses();
        var current = SnapshotMapper.Capture(engine);
        // Имитация файла v7: поле emotionCauses отсутствует; поля версии 9 (initial/maxHistory)
        // тоже снимаются — валидатор снапшота (§10) отклоняет данные, присутствующие вопреки
        // версионным воротам, поэтому корректная фикстура v7 их не содержит.
        var legacy = current with
        {
            Version = 7,
            // Этап C: поля версии 12 (merits) тоже снимаются — по тому же правилу §10.8.
            Npcs = current.Npcs.Select(n => n with { EmotionCauses = null, Merits = null, Roles = null }).ToList(),
            Edges = current.Edges.Select(e => e with { Initial = null, MaxHistory = null }).ToList(),
            // Поля версии 11 тоже снимаются: валидатор отклоняет данные вопреки версии (§10.8).
            MaxRumorsPerNpc = null,
            // Подэтап S2: секция roleExpectations версии 14 снимается тем же правилом §10.8.
            RoleExpectations = null,
        };

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(legacy)));

        var state = restored.Engine.GetState(1);
        Assert.True(state.Emotions[EmotionKind.Distress] > 0f); // эмоции сохранились
        foreach (var kind in EmotionVector.AllKinds)
        {
            Assert.Null(state.CauseOf(kind));
        }
    }
}
