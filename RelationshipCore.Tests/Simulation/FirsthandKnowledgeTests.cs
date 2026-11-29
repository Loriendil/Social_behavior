using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// R6-A1: восприятие события из первых рук (<see cref="SocialDynamicsEngine.Perceive"/>)
/// записывает знание очевидца о действии (certainty 1.0, sourceId = сам воспринимающий)
/// и косвенное ребро ActionKnowledge, замыкая цепочку «событие → знание → слух».
/// </summary>
public class FirsthandKnowledgeTests
{
    private static readonly ActionId Action = new(1);

    /// <summary>
    /// Стенд: NPC 1 (агент), 2 (пациент), 3 (очевидец) с узлами графа и действием в словаре.
    /// Дополнительные NPC регистрируются по требованию через <see cref="AddNpc"/>.
    /// </summary>
    private static (SocialDynamicsEngine Engine, DeepGraph Graph) CreateStand()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Action, -0.8f);
        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { 1, 2, 3 })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        return (engine, graph);
    }

    private static void AddNpc(SocialDynamicsEngine engine, DeepGraph graph, int id)
    {
        graph.AddNode(new Node(id));
        engine.RegisterNpc(id);
    }

    private static GameEvent Occurred(int agentId, int patientId) =>
        GameEvent.Occurred(agentId, Action, patientId);

    [Fact]
    public void Perceive_WithIdentifiedAgent_RecordsFirsthandKnowledge()
    {
        var (engine, graph) = CreateStand();

        engine.Perceive(3, Occurred(agentId: 1, patientId: 2), time: 0f);

        var item = Assert.Single(engine.RumorsOf(3));
        Assert.Equal(1f, item.Certainty);
        Assert.Equal(3, item.SourceId); // очевидец — сам источник, не пересказчик
        Assert.Equal(1, item.FromId);
        Assert.Equal(2, item.ToId);
        var knowledge = Assert.IsType<ActionKnowledge>(item.Relationship);
        Assert.Equal(1, knowledge.AgentId);
        Assert.Equal(Action.Value, knowledge.ActionValue);
        Assert.Equal(2, knowledge.PatientId);

        // Косвенное ребро «знание 3: 1 → 2», как в успешной ветке ReceiveRumor.
        var indirect = graph.GetIndirectEdges(graph.GetNode(3)!)
            .SingleOrDefault(e => e.From.EntityId == 1 && e.To.EntityId == 2);
        Assert.NotNull(indirect);
        Assert.IsType<ActionKnowledge>(indirect!.Relationship);
    }

    [Fact]
    public void Perceive_Prospective_RecordsNoKnowledge()
    {
        // Astra B (TASK_cleanup_pre_stageC_rev1.md): ожидаемое событие — не факт:
        // знание «Боб собирается украсть» нельзя записывать и пересказывать как «украл».
        var (engine, graph) = CreateStand();

        engine.Perceive(3, GameEvent.Prospective(agentId: 1, Action, patientId: 2, certainty: 0.5f), time: 0f);

        Assert.Empty(engine.RumorsOf(3));
        Assert.Empty(graph.GetIndirectEdges(graph.GetNode(3)!));
    }

    [Fact]
    public void Perceive_Disconfirmed_RecordsNoKnowledge()
    {
        // Astra B: несбывшееся ожидание — тоже не факт для пересказа.
        var (engine, graph) = CreateStand();

        engine.Perceive(3, GameEvent.Disconfirmed(agentId: 1, Action, patientId: 2), time: 0f);

        Assert.Empty(engine.RumorsOf(3));
        Assert.Empty(graph.GetIndirectEdges(graph.GetNode(3)!));
    }

    [Fact]
    public void Perceive_NoAgent_RecordsNoKnowledge()
    {
        var (engine, _) = CreateStand();

        engine.Perceive(3, GameEvent.Occurred(GameEvent.NoAgent, Action, patientId: 2), time: 0f);

        Assert.Empty(engine.RumorsOf(3));
    }

    [Fact]
    public void Perceive_UnknownAgent_RecordsNoKnowledge()
    {
        var (engine, _) = CreateStand();

        engine.Perceive(3, GameEvent.Occurred(GameEvent.UnknownAgent, Action, patientId: 2), time: 0f);

        Assert.Empty(engine.RumorsOf(3));
    }

    [Fact]
    public void Perceive_Twice_SameAction_KeepsSingleKnowledgeItem()
    {
        var (engine, _) = CreateStand();

        engine.Perceive(3, Occurred(agentId: 1, patientId: 2), time: 0f);
        engine.Perceive(3, Occurred(agentId: 1, patientId: 2), time: 5f);

        var item = Assert.Single(engine.RumorsOf(3));
        Assert.Equal(1f, item.Certainty);
        Assert.Equal(5f, item.Time); // запись замещена, время обновлено на момент последнего наблюдения
    }

    [Fact]
    public void Perceive_AfterWeakRumor_FirsthandKnowledgeReplacesIt()
    {
        var (engine, _) = CreateStand();

        // Очевидец сначала получил пересказ с деградированной уверенностью.
        var rumor = new KnowledgeItem(1, 2, new ActionKnowledge(1, Action.Value, 2), certainty: 0.8f, sourceId: 1, time: 0f);
        Assert.True(engine.ReceiveRumor(3, rumor, time: 0f));
        Assert.Equal(0.8f, Assert.Single(engine.RumorsOf(3)).Certainty);

        // ...а затем увидел событие сам: наблюдение сильнее пересказа.
        engine.Perceive(3, Occurred(agentId: 1, patientId: 2), time: 1f);

        var item = Assert.Single(engine.RumorsOf(3));
        Assert.Equal(1f, item.Certainty);
        Assert.Equal(3, item.SourceId);
    }

    [Fact]
    public void ReceiveRumor_AfterFirsthandKnowledge_WeakerRumorRejected()
    {
        var (engine, _) = CreateStand();

        engine.Perceive(3, Occurred(agentId: 1, patientId: 2), time: 0f);

        // Обратное направление: пересказ (0.8) не вытесняет знание очевидца (1.0) —
        // сила существующей записи выше присланной.
        var rumor = new KnowledgeItem(1, 2, new ActionKnowledge(1, Action.Value, 2), certainty: 0.8f, sourceId: 1, time: 1f);
        Assert.False(engine.ReceiveRumor(3, rumor, time: 1f));

        var item = Assert.Single(engine.RumorsOf(3));
        Assert.Equal(1f, item.Certainty);
        Assert.Equal(3, item.SourceId);
    }

    [Fact]
    public void PerceiveRumor_DoesNotUpgradeCertaintyToOne()
    {
        // Ключевой тест п. 4 R6-A1: слух о действии превращается в GameEvent и прогоняется
        // через Perceive, но это НЕ наблюдение — уверенность остаётся деградированной (0.8),
        // а не поднимается до 1.0.
        var (engine, graph) = CreateStand();
        AddNpc(engine, graph, 4);
        var item = new KnowledgeItem(1, 2, new ActionKnowledge(1, Action.Value, 2), certainty: 1f, sourceId: 1, time: 0f);
        Assert.True(engine.ReceiveRumor(1, item, time: 0f));

        bool relayOk = engine.RelayAndPerceive(1, 4, item, time: 1f, out bool accepted);

        Assert.True(relayOk);
        Assert.True(accepted);
        var stored = Assert.Single(engine.RumorsOf(4));
        Assert.Equal(0.8f, stored.Certainty, precision: 5); // 1.0 × HopDecay 0.8
        Assert.Equal(1, stored.SourceId); // источник — пересказчик 1, а не сам слушатель
    }

    [Fact]
    public void Witness_ThenRelay_WorksWithoutSeeding()
    {
        // Сквозная цепочка R6-A1: очевидец передаёт слух без предварительной закладки знания.
        var (engine, graph) = CreateStand();
        AddNpc(engine, graph, 4);

        engine.Perceive(3, Occurred(agentId: 1, patientId: 2), time: 0f);

        bool relayOk = engine.RelayRumor(3, 4, fromId: 1, toId: 2, typeof(ActionKnowledge), time: 1f);

        Assert.True(relayOk);
        var stored = Assert.Single(engine.RumorsOf(4));
        Assert.Equal(0.8f, stored.Certainty, precision: 5);
        Assert.Equal(3, stored.SourceId);
    }

    [Fact]
    public void Witness_Relay_ThenSecondRelay_DegradesAcrossHops()
    {
        // Цепочка из двух хопов от очевидца: 1.0 → 0.8 → 0.64.
        var (engine, graph) = CreateStand();
        AddNpc(engine, graph, 4);
        AddNpc(engine, graph, 5);

        engine.Perceive(3, Occurred(agentId: 1, patientId: 2), time: 0f);
        Assert.True(engine.RelayRumor(3, 4, fromId: 1, toId: 2, typeof(ActionKnowledge), time: 1f));
        Assert.True(engine.RelayRumor(4, 5, fromId: 1, toId: 2, typeof(ActionKnowledge), time: 2f));

        Assert.Equal(0.8f, Assert.Single(engine.RumorsOf(4)).Certainty, precision: 5);
        var secondHop = Assert.Single(engine.RumorsOf(5));
        Assert.Equal(0.64f, secondHop.Certainty, precision: 5);
        Assert.Equal(4, secondHop.SourceId);
    }

    [Fact]
    public void Perceive_SelfAction_RecordsFirsthandKnowledge()
    {
        // perceiver == agent: собственное действие тоже является наблюдением из первых рук
        // (социальный апдейт отбрасывается, но знание записывается).
        var (engine, graph) = CreateStand();

        engine.Perceive(1, Occurred(agentId: 1, patientId: 2), time: 0f);

        var item = Assert.Single(engine.RumorsOf(1));
        Assert.Equal(1f, item.Certainty);
        Assert.Equal(1, item.SourceId);

        // Владелец ребра совпадает с агентом — ребро прямое, а не косвенное.
        var ownerNode = graph.GetNode(1)!;
        Assert.Empty(graph.GetIndirectEdges(ownerNode));
        Assert.Contains(graph.GetEdges(ownerNode),
            e => e.From.EntityId == 1 && e.To.EntityId == 2 && e.Relationship is ActionKnowledge);
    }

    [Fact]
    public void Perceive_NonNpcPatient_CreatesIndirectEdge()
    {
        // Пациент — не-NPC сущность (концепт), узла в графе нет: неявная регистрация (E4-K6),
        // как в UpdateRelation. Иначе знание о событиях над концептами терялось бы.
        var (engine, graph) = CreateStand();

        engine.Perceive(3, Occurred(agentId: 1, patientId: 100), time: 0f);

        var item = Assert.Single(engine.RumorsOf(3));
        Assert.Equal(100, item.ToId);
        var indirect = graph.GetIndirectEdges(graph.GetNode(3)!)
            .SingleOrDefault(e => e.From.EntityId == 1 && e.To.EntityId == 100);
        Assert.NotNull(indirect);
    }

    [Fact]
    public void Perceive_FirsthandKnowledge_RespectsMaxRumorsPerNpc()
    {
        // Записи очевидца участвуют в вытеснении наравне со слухами (EvictOldestRumorsIfNeeded).
        var (engine, _) = CreateStand();
        engine.MaxRumorsPerNpc = 1;

        engine.Perceive(3, Occurred(agentId: 1, patientId: 2), time: 0f);
        engine.Perceive(3, Occurred(agentId: 2, patientId: 1), time: 1f);

        var item = Assert.Single(engine.RumorsOf(3));
        Assert.Equal(2, item.FromId); // вытеснена самая старая запись (t=0)
        Assert.Equal(1, item.ToId);
        Assert.Equal(1f, item.Time);
    }

    [Fact]
    public void Snapshot_RoundTrip_IncludesFirsthandKnowledge()
    {
        // Тест переименован из Snapshot_Version8_RoundTrip_IncludesFirsthandKnowledge по §9
        // TASK_implementation_state_integrity_rev1.md: текущая версия формата — 9.
        var (engine, graph) = CreateStand();
        engine.Perceive(3, Occurred(agentId: 1, patientId: 2), time: 0f);

        var snapshot = SnapshotMapper.Capture(engine);
        Assert.Equal(SnapshotMapper.CurrentVersion, snapshot.Version);
        var rumorSnapshot = Assert.Single(snapshot.Rumors!);
        Assert.Equal(3, rumorSnapshot.OwnerId);
        Assert.Equal(3, rumorSnapshot.SourceId);
        Assert.Equal(1f, rumorSnapshot.Certainty);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(snapshot)));

        var item = Assert.Single(restored.Engine.RumorsOf(3));
        Assert.Equal(1f, item.Certainty);
        Assert.Equal(3, item.SourceId);
        Assert.IsType<ActionKnowledge>(item.Relationship);
        Assert.NotNull(restored.Graph.GetIndirectEdges(restored.Graph.GetNode(3)!)
            .SingleOrDefault(e => e.From.EntityId == 1 && e.To.EntityId == 2));
    }

    [Fact]
    public void Snapshot_RumorSection_ContainsBothFirsthandAndRelayed()
    {
        // Тест переименован из Snapshot_Version8_RumorSection_ContainsBothFirsthandAndRelayed
        // по §9 TASK_implementation_state_integrity_rev1.md: текущая версия формата — 9.
        // Секция rumors содержит записи обоих видов: знание очевидца
        // (sourceId == ownerId, certainty == 1) и принятый слух (sourceId != ownerId, certainty < 1).
        var (engine, graph) = CreateStand();
        AddNpc(engine, graph, 4);
        engine.Perceive(3, Occurred(agentId: 1, patientId: 2), time: 0f);
        Assert.True(engine.RelayRumor(3, 4, fromId: 1, toId: 2, typeof(ActionKnowledge), time: 1f));

        var snapshot = SnapshotJson.Deserialize(SnapshotJson.Serialize(SnapshotMapper.Capture(engine)));

        Assert.Equal(SnapshotMapper.CurrentVersion, snapshot.Version);
        Assert.Equal(2, snapshot.Rumors!.Count);
        var firsthand = Assert.Single(snapshot.Rumors, r => r.OwnerId == 3);
        Assert.Equal(3, firsthand.SourceId);
        Assert.Equal(1f, firsthand.Certainty);
        var relayed = Assert.Single(snapshot.Rumors, r => r.OwnerId == 4);
        Assert.Equal(3, relayed.SourceId);
        Assert.Equal(0.8f, relayed.Certainty, precision: 5);
    }
}
