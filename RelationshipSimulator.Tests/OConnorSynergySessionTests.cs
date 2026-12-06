using System.IO;
using RelationshipCore;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Groups;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;
using RelationshipSimulator;

namespace RelationshipSimulator.Tests;

/// <summary>
/// Слой сессии подэтапа S1, исправление Reset (TASK_GLM_oconnor_synergy_s1_reset_fix.md):
/// три состояния членства (Unknown / BelievedMember / BelievedNotMember) переживают
/// ResetPreservingConfig и RunScenario(reset: true) — значение, ровно одно ребро и
/// ровно одна запись с метаданными Certainty/SourceId/Time; прямой путь
/// SnapshotMapper.Restore → ApplyRestored покрыт отдельно; записи, несовместимые с новым
/// конфигом, отбрасываются без воскрешения удалённых сущностей (§2.1.6 — согласованное
/// поведение, не молчаливая семантика); фильтр совместимости по источнику изолирован
/// отдельным стражем (TASK_GLM_oconnor_synergy_s1_reset_source_test.md).
/// </summary>
public class OConnorSynergySessionTests
{
    private const int Knower = 1, Subject = 2, Group = 99;

    private static void Configure(SimulationSession session, bool withGroup = true, bool withSubject = true) =>
        session.ResetPreservingConfig(
            withSubject ? new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) } : new[] { new NpcConfig(1, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objects: withGroup ? new[] { Group } : Array.Empty<int>());

    private static IRelationship? BeliefOf(SimulationSession session, int knower, int subject, int group)
    {
        var owner = session.Graph.GetNode(knower);
        var subjectNode = session.Graph.GetNode(subject);
        var groupNode = session.Graph.GetNode(group);
        if (owner is null || subjectNode is null || groupNode is null)
        {
            return null;
        }

        return session.Graph.GetNodeEdge(owner, subjectNode, groupNode, typeof(MembershipBelief))
            ?.Relationship;
    }

    private static int BeliefEdgeCount(SimulationSession session, int knower, int subject, int group)
    {
        var owner = session.Graph.GetNode(knower);
        var subjectNode = session.Graph.GetNode(subject);
        var groupNode = session.Graph.GetNode(group);
        if (owner is null || subjectNode is null || groupNode is null)
        {
            return 0;
        }

        return session.Graph.GetEdges(owner, subjectNode, groupNode)
            .Count(e => e.Relationship is MembershipBelief);
    }

    // ===================== §4.1: Reset отдельно для двух значений =====================

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reset_PreservesMembershipBelief_BothValues(bool isMember)
    {
        // Метаданные проверяются строго: источник — НЕ владелец (внешнее происхождение),
        // поэтому сохранение SourceId/Certainty/Time видно безусловно.
        var session = new SimulationSession();
        Configure(session);
        Assert.True(session.Engine.KnowMembership(Knower, Subject, Group, isMember, 0.6f, sourceId: Subject, time: 4f));

        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objects: new[] { Group });

        var belief = Assert.IsType<MembershipBelief>(BeliefOf(session, Knower, Subject, Group));
        Assert.Equal(isMember, belief.IsMember);
        Assert.Equal(1, BeliefEdgeCount(session, Knower, Subject, Group)); // ровно одно ребро
        var item = Assert.Single(session.Engine.RumorsOf(Knower)); // ровно одна запись
        var stored = Assert.IsType<MembershipBelief>(item.Relationship);
        Assert.Equal(isMember, stored.IsMember);
        Assert.Equal(0.6f, item.Certainty, precision: 5);
        Assert.Equal(Subject, item.SourceId);
        Assert.Equal(4f, item.Time, precision: 5);
    }

    [Fact]
    public void Reset_UnknownState_StaysUnknown()
    {
        // §4.2: Unknown — отсутствие и ребра, и записи до и после reset.
        var session = new SimulationSession();
        Configure(session);

        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objects: new[] { Group });

        Assert.Null(BeliefOf(session, Knower, Subject, Group));
        Assert.Empty(session.Engine.RumorsOf(Knower));
    }

    // ============== §2.1.6: несовместимые записи отбрасываются без воскрешения ==============

    [Fact]
    public void Reset_DropsIncompatibleBeliefs_ResurrectingForbidden()
    {
        // Согласованное поведение (§2.1.6): запись, несовместимую с новым конфигом,
        // сохранить нельзя без воскрешения удалённой сущности — reset её отбрасывает
        // и НЕ создаёт узел обратно. Три случая здесь: группа, субъект, владелец.
        // Четвёртый — источник — изолирован в Reset_DropsBelief_WhenOnlySourceRemoved:
        // прежний блок совпадал по id с субъектом, и условие SourceId не проверялось
        // независимо от условия субъекта.

        // Группа удалена из конфига.
        var session = new SimulationSession();
        Configure(session);
        Assert.True(session.Engine.KnowMembership(Knower, Subject, Group, true, 0.6f, Subject, 4f));
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
        Assert.Null(session.Graph.GetNode(Group)); // узел не воскрешён
        Assert.Null(BeliefOf(session, Knower, Subject, Group));
        Assert.Empty(session.Engine.RumorsOf(Knower));

        // Субъект удалён из конфига.
        session = new SimulationSession();
        Configure(session);
        Assert.True(session.Engine.KnowMembership(Knower, Subject, Group, true, 0.6f, Subject, 4f));
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objects: new[] { Group });
        Assert.Null(session.Graph.GetNode(Subject));
        Assert.Empty(session.Engine.RumorsOf(Knower));

        // Владелец удалён из конфига: запись восстанавливать некуда.
        session = new SimulationSession();
        Configure(session);
        Assert.True(session.Engine.KnowMembership(Subject, Knower, Group, true, 0.6f, Subject, 4f));
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objects: new[] { Group });
        Assert.Null(session.Graph.GetNode(Subject));
        Assert.Empty(session.Engine.RumorsOf(Subject));
    }

    [Fact]
    public void Reset_DropsBelief_WhenOnlySourceRemoved()
    {
        // Изолированный страж фильтра совместимости по источнику
        // (TASK_GLM_oconnor_synergy_s1_reset_source_test.md, поведение §2.1.6):
        // в новом конфиге сохранены владелец, субъект и группа, удалён ТОЛЬКО источник —
        // запись отбрасывается единственно из-за условия newNodeIds.Contains(SourceId).
        // Проверяется фильтр, не зависящий от значения членства, поэтому один [Fact]
        // без параметризации true/false. Без фильтра перезасеивание дошло бы до
        // ReceiveRumor с отсутствующим узлом-источником, который требуется ядру.
        const int RemovedSource = 3;

        // (1) Начальный конфиг: NPC 1, NPC 2, NPC 3 и группа 99.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f), new NpcConfig(RemovedSource, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objects: new[] { Group });

        // (2)–(3) Убеждение принято (источник — NPC 3, не владелец и не субъект),
        // запись существует, узел источника присутствует.
        Assert.True(session.Engine.KnowMembership(Knower, Subject, Group, true, 0.6f, sourceId: RemovedSource, time: 4f));
        Assert.NotNull(BeliefOf(session, Knower, Subject, Group));
        var seeded = Assert.Single(session.Engine.RumorsOf(Knower));
        Assert.IsType<MembershipBelief>(seeded.Relationship);
        Assert.NotNull(session.Graph.GetNode(RemovedSource));

        // (4) Reset: остаются NPC 1, NPC 2 и группа 99; источник NPC 3 удалён.
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objects: new[] { Group });

        // (5) Владелец, субъект и группа сохранены — отбрасывание вызвано именно
        // удалением источника; узел источника не воскрешён, знание не восстановлено:
        // ни ребра, ни записи.
        Assert.NotNull(session.Graph.GetNode(Knower));
        Assert.NotNull(session.Graph.GetNode(Subject));
        Assert.NotNull(session.Graph.GetNode(Group));
        Assert.Null(session.Graph.GetNode(RemovedSource)); // узел не воскрешён
        Assert.Null(BeliefOf(session, Knower, Subject, Group)); // ребро не восстановлено
        Assert.Empty(session.Engine.RumorsOf(Knower)); // записи нет
    }

    // ============== §4.3: RunScenario(reset: true) для всех трёх состояний ==============

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RunScenario_ResetTrue_PreservesMembershipBelief(bool isMember)
    {
        // Сброс через прогон — тот же путь ResetPreservingConfig изнутри RunScenario.
        var session = new SimulationSession();
        Configure(session);
        Assert.True(session.Engine.KnowMembership(Knower, Subject, Group, isMember, 0.6f, Subject, 4f));

        var result = session.RunScenario(Array.Empty<EventRow>(), reset: true);

        Assert.True(result.Success);
        var belief = Assert.IsType<MembershipBelief>(BeliefOf(session, Knower, Subject, Group));
        Assert.Equal(isMember, belief.IsMember);
        Assert.Equal(1, BeliefEdgeCount(session, Knower, Subject, Group));
        var item = Assert.Single(session.Engine.RumorsOf(Knower));
        Assert.Equal(isMember, ((MembershipBelief)item.Relationship).IsMember);
        Assert.Equal(0.6f, item.Certainty, precision: 5);
        Assert.Equal(Subject, item.SourceId);
        Assert.Equal(4f, item.Time, precision: 5);
    }

    [Fact]
    public void RunScenario_ResetTrue_UnknownState_StaysUnknown()
    {
        var session = new SimulationSession();
        Configure(session);

        var result = session.RunScenario(Array.Empty<EventRow>(), reset: true);

        Assert.True(result.Success);
        Assert.Null(BeliefOf(session, Knower, Subject, Group));
        Assert.Empty(session.Engine.RumorsOf(Knower));
    }

    [Fact]
    public void RunScenario_ResetTrue_Twice_BeliefNotDuplicated()
    {
        // Идемпотентность: повторный reset не дублирует ребро/запись (сбор идёт из
        // живого движка, в котором запись уже одна).
        var session = new SimulationSession();
        Configure(session);
        Assert.True(session.Engine.KnowMembership(Knower, Subject, Group, true, 0.6f, Subject, 4f));

        Assert.True(session.RunScenario(Array.Empty<EventRow>(), reset: true).Success);
        Assert.True(session.RunScenario(Array.Empty<EventRow>(), reset: true).Success);

        Assert.Equal(1, BeliefEdgeCount(session, Knower, Subject, Group));
        Assert.Single(session.Engine.RumorsOf(Knower));
    }

    // ============== §2.2/§4.4: прямой путь ApplyRestored для трёх состояний ==============

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ApplyRestored_PreservesMembershipBelief_BothValues(bool isMember)
    {
        var session = new SimulationSession();
        Configure(session);
        Assert.True(session.Engine.KnowMembership(Knower, Subject, Group, isMember, 0.6f, Subject, 4f));

        var snapshot = SnapshotMapper.Capture(session.Engine);
        var restored = SnapshotMapper.Restore(snapshot);

        var target = new SimulationSession();
        target.ApplyRestored(restored, snapshot, path: null);

        var belief = Assert.IsType<MembershipBelief>(BeliefOf(target, Knower, Subject, Group));
        Assert.Equal(isMember, belief.IsMember);
        Assert.Equal(1, BeliefEdgeCount(target, Knower, Subject, Group));
        var item = Assert.Single(target.Engine.RumorsOf(Knower));
        Assert.Equal(isMember, ((MembershipBelief)item.Relationship).IsMember);
        Assert.Equal(0.6f, item.Certainty, precision: 5);
        Assert.Equal(Subject, item.SourceId);
        Assert.Equal(4f, item.Time, precision: 5);
    }

    [Fact]
    public void ApplyRestored_UnknownState_StaysUnknown()
    {
        var session = new SimulationSession();
        Configure(session);

        var snapshot = SnapshotMapper.Capture(session.Engine);
        var restored = SnapshotMapper.Restore(snapshot);

        var target = new SimulationSession();
        target.ApplyRestored(restored, snapshot, path: null);

        Assert.Null(BeliefOf(target, Knower, Subject, Group));
        Assert.Empty(target.Engine.RumorsOf(Knower));
    }

    // ============== Существующие пути Save/Load и Replay — без изменений ==============

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveLoad_PreservesBothBeliefStates(bool isMember)
    {
        var session = new SimulationSession();
        Configure(session);
        Assert.True(session.Engine.KnowMembership(Knower, Subject, Group, isMember, 1f, Knower, 0f));

        string path = Path.Combine(Path.GetTempPath(), $"s1-{Guid.NewGuid():N}.json");
        try
        {
            await session.SaveToAsync(path, Array.Empty<EventRow>());

            var loaded = new SimulationSession();
            var result = await loaded.LoadFromAsync(path);
            Assert.True(result.Success);

            var belief = Assert.IsType<MembershipBelief>(BeliefOf(loaded, Knower, Subject, Group));
            Assert.Equal(isMember, belief.IsMember);
            var item = Assert.Single(loaded.Engine.RumorsOf(Knower));
            Assert.Equal(isMember, ((MembershipBelief)item.Relationship).IsMember);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task SaveLoad_UnknownState_StaysUnknown()
    {
        var session = new SimulationSession();
        Configure(session);

        string path = Path.Combine(Path.GetTempPath(), $"s1-{Guid.NewGuid():N}.json");
        try
        {
            await session.SaveToAsync(path, Array.Empty<EventRow>());
            var loaded = new SimulationSession();
            Assert.True((await loaded.LoadFromAsync(path)).Success);

            Assert.Null(BeliefOf(loaded, Knower, Subject, Group));
            Assert.Empty(loaded.Engine.RumorsOf(Knower));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ReplayFromSnapshot_KeepsBeliefAndProducesPride()
    {
        // Replay из снапшота baseline: загруженное убеждение живёт и в baseline-движке
        // SampleEmotions — Pride переживается и в прогоне, и на replay-сетке.
        var session = new SimulationSession();
        Configure(session);
        // Объективное членство перцепиента в группе + субъективное убеждение об агенте;
        // solidarity к агенту задаёт u = 0.9.
        var perceiverNode = session.Graph.GetNode(Knower)!;
        var groupNode = session.Graph.GetNode(Group)!;
        session.Graph.AddDirectEdge(new RelationshipCore.Edges.Edge(perceiverNode, groupNode, MemberRelationship.Instance));
        session.Engine.SetInitialRelation(Knower, Subject, new RelationshipCore.Dynamics.SocialRelation(0f, 0f, 0f, 0.9f));
        Assert.True(session.Engine.KnowMembership(Knower, Subject, Group, true, 1f, Knower, 0f));
        session.AddAction();
        session.Actions.SetEffect(new ActionId(1), 0.5f);
        session.Engine.GetState(Knower).Appraisal.SetPraise(new ActionId(1), 0.8f);

        var events = new[]
        {
            new EventRow { Kind = StepKind.Event, PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 1f },
        };

        string path = Path.Combine(Path.GetTempPath(), $"s1-replay-{Guid.NewGuid():N}.json");
        try
        {
            // Снимок ДО прогона: убеждение и объективное членство входят в снапшот.
            await session.SaveToAsync(path, Array.Empty<EventRow>());
            var loaded = new SimulationSession();
            Assert.True((await loaded.LoadFromAsync(path)).Success);

            // Новый шаг поверх загрузки: Pride = 0.8·0.9 = 0.72 и в живом прогоне...
            var run = loaded.RunScenario(events, reset: false);
            Assert.True(run.Success);
            Assert.Equal(0.72f, loaded.Engine.GetState(1).Emotions[EmotionKind.Pride], precision: 5);

            // ...и на replay-сетке (baseline-движок восстановлен из загруженного снапшота).
            var grid = loaded.SampleEmotions(2);
            var atOne = grid.Single(s => s.NpcId == 1 && s.Time == 1f);
            Assert.Equal(0.72f, atOne.Emotions[EmotionKind.Pride], precision: 5);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
