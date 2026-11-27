using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Ключ знания (§6 TASK_implementation_state_integrity_rev1.md): разные действия одной пары —
/// разные знания; ретрансляция передаёт только хранимое знание; вытеснение согласовано
/// с графом; снапшот хранит согласованное множество записей.
/// </summary>
public class ActionKnowledgeKeyTests
{
    private static readonly ActionId Hit = new(1);
    private static readonly ActionId Insult = new(2);

    /// <summary>Стенд: NPC 1 (агент), 2 (пациент), 3 (очевидец); 4+ по требованию через AddNpc.</summary>
    private static (SocialDynamicsEngine Engine, DeepGraph Graph) CreateStand()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Hit, -0.8f);
        actions.SetEffect(Insult, -0.6f);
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

    [Fact]
    public void FirsthandKnowledge_TwoDifferentActionsOfSamePair_Coexist()
    {
        // Исходный симптом §3: два разных действия одного агента над одним пациентом
        // оставляли у очевидца только одно KnowledgeItem — последнее.
        var (engine, graph) = CreateStand();

        engine.Perceive(3, GameEvent.Occurred(agentId: 1, Hit, patientId: 2), time: 0f);
        engine.Perceive(3, GameEvent.Occurred(agentId: 1, Insult, patientId: 2), time: 1f);

        var rumors = engine.RumorsOf(3);
        Assert.Equal(2, rumors.Count);
        Assert.Contains(rumors, r => ((ActionKnowledge)r.Relationship).ActionValue == Hit.Value);
        Assert.Contains(rumors, r => ((ActionKnowledge)r.Relationship).ActionValue == Insult.Value);

        // Граф хранит согласованное множество: два ребра ActionKnowledge на паре (1, 2).
        var owner = graph.GetNode(3)!;
        var from = graph.GetNode(1)!;
        var to = graph.GetNode(2)!;
        var knowledgeEdges = graph.GetEdges(owner, from, to)
            .Where(e => e.Relationship is ActionKnowledge)
            .ToList();
        Assert.Equal(2, knowledgeEdges.Count);
        Assert.Contains(knowledgeEdges, e => ((ActionKnowledge)e.Relationship).ActionValue == Hit.Value);
        Assert.Contains(knowledgeEdges, e => ((ActionKnowledge)e.Relationship).ActionValue == Insult.Value);
    }

    [Fact]
    public void FirsthandKnowledge_SameActionAgain_UpdatesTimeWithoutDuplicating()
    {
        // §6.7: повторное наблюдение того же факта — одна запись с новым временем.
        var (engine, graph) = CreateStand();

        engine.Perceive(3, GameEvent.Occurred(agentId: 1, Hit, patientId: 2), time: 0f);
        engine.Perceive(3, GameEvent.Occurred(agentId: 1, Hit, patientId: 2), time: 5f);

        var item = Assert.Single(engine.RumorsOf(3));
        Assert.Equal(5f, item.Time);
        var owner = graph.GetNode(3)!;
        Assert.Single(graph.GetEdges(owner, graph.GetNode(1)!, graph.GetNode(2)!),
            e => e.Relationship is ActionKnowledge);
    }

    [Fact]
    public void ReceiveRumor_DifferentActionSamePair_IsSeparateKnowledge()
    {
        var (engine, graph) = CreateStand();

        var first = new KnowledgeItem(1, 2, new ActionKnowledge(1, Hit.Value, 2), certainty: 1f, sourceId: 1, time: 0f);
        var second = new KnowledgeItem(1, 2, new ActionKnowledge(1, Insult.Value, 2), certainty: 1f, sourceId: 1, time: 1f);

        Assert.True(engine.ReceiveRumor(3, first, time: 0f));
        Assert.True(engine.ReceiveRumor(3, second, time: 1f));

        Assert.Equal(2, engine.RumorsOf(3).Count);
    }

    [Fact]
    public void ReceiveRumor_SameFactWeakerThenStronger_ReplacesByTrustRule()
    {
        // Более слабый/сильный пересказ ОДНОГО факта сравнивается по-прежнему (§6.3):
        // второй (более достоверный) пересказ того же действия заменяет первый.
        var (engine, _) = CreateStand();

        var weak = new KnowledgeItem(1, 2, new ActionKnowledge(1, Hit.Value, 2), certainty: 0.5f, sourceId: 1, time: 0f);
        var strong = new KnowledgeItem(1, 2, new ActionKnowledge(1, Hit.Value, 2), certainty: 1f, sourceId: 1, time: 1f);

        Assert.True(engine.ReceiveRumor(3, weak, time: 0f));
        Assert.True(engine.ReceiveRumor(3, strong, time: 1f));

        var stored = Assert.Single(engine.RumorsOf(3));
        Assert.Equal(1f, stored.Certainty);
        Assert.Equal(1f, stored.Time);
    }

    [Fact]
    public void RelayRumor_ForgedAction_Rejected()
    {
        // Исходный симптом §3: источник знает действие 1, публичный relay с подменённым
        // действием 99 для той же пары и типа проходил, получатель сохранял действие 99.
        var (engine, graph) = CreateStand();
        AddNpc(engine, graph, 4);
        engine.Perceive(3, GameEvent.Occurred(agentId: 1, Hit, patientId: 2), time: 0f);

        var forged = new KnowledgeItem(1, 2, new ActionKnowledge(1, 99, 2), certainty: 1f, sourceId: 3, time: 1f);
        bool relayOk = engine.RelayAndPerceive(3, 4, forged, time: 1f, out bool accepted);

        Assert.False(relayOk);
        Assert.False(accepted);
        Assert.Empty(engine.RumorsOf(4));
    }

    [Fact]
    public void RelayRumor_ForgedCertainty_RelaysStoredNotForged()
    {
        // §6.6: при совпадении ключа факта передаётся ХРАНИМОЕ знание — присланная извне
        // certainty не используется. У 4 знание с certainty 0.8 (после хопа от очевидца 3);
        // relay с подменённой certainty 1.0 обязан передать 0.8 × 0.8 = 0.64, а не 0.8.
        var (engine, graph) = CreateStand();
        AddNpc(engine, graph, 4);
        AddNpc(engine, graph, 5);
        engine.Perceive(3, GameEvent.Occurred(agentId: 1, Hit, patientId: 2), time: 0f);
        Assert.True(engine.RelayRumor(3, 4, fromId: 1, toId: 2, typeof(ActionKnowledge), time: 1f));

        var forged = new KnowledgeItem(1, 2, new ActionKnowledge(1, Hit.Value, 2), certainty: 1f, sourceId: 4, time: 2f);
        bool relayOk = engine.RelayAndPerceive(4, 5, forged, time: 2f, out bool accepted);

        Assert.True(relayOk);
        Assert.True(accepted);
        var stored = Assert.Single(engine.RumorsOf(5));
        Assert.Equal(0.64f, stored.Certainty, precision: 5);
    }

    [Fact]
    public void RelayRumor_ByPairAmbiguousWithoutActionId_Rejected()
    {
        // §6.5: старый relay по (from, to, type) при нескольких действиях пары не выбирает
        // молча первый факт — отклоняется; явный actionId выбирает конкретное знание.
        var (engine, graph) = CreateStand();
        AddNpc(engine, graph, 4);
        engine.Perceive(3, GameEvent.Occurred(agentId: 1, Hit, patientId: 2), time: 0f);
        engine.Perceive(3, GameEvent.Occurred(agentId: 1, Insult, patientId: 2), time: 1f);

        Assert.False(engine.RelayRumor(3, 4, fromId: 1, toId: 2, typeof(ActionKnowledge), time: 2f));
        Assert.Empty(engine.RumorsOf(4));

        Assert.True(engine.RelayRumor(3, 4, fromId: 1, toId: 2, typeof(ActionKnowledge), time: 2f, actionId: Insult.Value));
        var stored = Assert.Single(engine.RumorsOf(4));
        Assert.Equal(Insult.Value, ((ActionKnowledge)stored.Relationship).ActionValue);
    }

    [Fact]
    public void Eviction_RemovesGraphEdgeToo()
    {
        // §6.8: вытеснение по MaxRumorsPerNpc не оставляет рассинхрон между _rumors и ребром.
        var (engine, graph) = CreateStand();
        engine.MaxRumorsPerNpc = 1;

        engine.Perceive(3, GameEvent.Occurred(agentId: 1, Hit, patientId: 2), time: 0f);
        engine.Perceive(3, GameEvent.Occurred(agentId: 1, Insult, patientId: 2), time: 1f);

        var item = Assert.Single(engine.RumorsOf(3));
        Assert.Equal(Insult.Value, ((ActionKnowledge)item.Relationship).ActionValue); // вытеснена самая старая

        var owner = graph.GetNode(3)!;
        var from = graph.GetNode(1)!;
        var to = graph.GetNode(2)!;
        // Ребра вытесненного знания (действие Hit) больше нет; ребро оставшегося — есть.
        Assert.Null(graph.GetNodeEdge(owner, from, to, new ActionKnowledge(1, Hit.Value, 2)));
        Assert.NotNull(graph.GetNodeEdge(owner, from, to, new ActionKnowledge(1, Insult.Value, 2)));
    }

    [Fact]
    public void Snapshot_TwoActionsOfSamePair_RoundTrip()
    {
        var (engine, graph) = CreateStand();
        engine.Perceive(3, GameEvent.Occurred(agentId: 1, Hit, patientId: 2), time: 0f);
        engine.Perceive(3, GameEvent.Occurred(agentId: 1, Insult, patientId: 2), time: 1f);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine))));

        var rumors = restored.Engine.RumorsOf(3);
        Assert.Equal(2, rumors.Count);
        Assert.Contains(rumors, r => ((ActionKnowledge)r.Relationship).ActionValue == Hit.Value);
        Assert.Contains(rumors, r => ((ActionKnowledge)r.Relationship).ActionValue == Insult.Value);

        var owner = restored.Graph.GetNode(3)!;
        var knowledgeEdges = restored.Graph
            .GetEdges(owner, restored.Graph.GetNode(1)!, restored.Graph.GetNode(2)!)
            .Where(e => e.Relationship is ActionKnowledge)
            .ToList();
        Assert.Equal(2, knowledgeEdges.Count);
    }

    [Fact]
    public void KnowledgeItem_ActionKnowledge_MismatchedCoordinates_Rejected()
    {
        // §6.2: координаты записи обязаны совпадать с фактом действия — malformed item
        // не должен создавать противоречивое знание.
        Assert.Throws<ArgumentException>(() =>
            new KnowledgeItem(fromId: 1, toId: 2, new ActionKnowledge(agentId: 1, actionId: 1, patientId: 3),
                certainty: 1f, sourceId: 1, time: 0f));
    }

    [Fact]
    public void LearnWithTrust_SameFactEdgeWithoutRumorRecord_CanStillBeOverridden()
    {
        // Сохранение семантики R4-C5 при новом ключе: ребро ТОГО ЖЕ факта, добавленное в граф
        // напрямую (без записи о слухе), не становится неперебиваемым — за силу существующего
        // берётся weight × TrustFloor, а не сырой вес-константа 1f.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        var david = new Node(4);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);
        graph.AddNode(david);
        graph.AddDirectEdge(new Edge(alice, bob, new SocialRelation(0.9f, 0f, 0f, 0f)));
        graph.AddEdge(alice, new Edge(charlie, david, new ActionKnowledge(agentId: 3, actionId: 1, patientId: 4)));

        var rumor = new KnowledgeItem(
            fromId: 3, toId: 4, new ActionKnowledge(agentId: 3, actionId: 1, patientId: 4),
            certainty: 1.0f, sourceId: 2, time: 0f);

        bool accepted = ConnectionLearning.LearnWithTrust(
            graph, alice, rumor, RelationshipWeights.Default, RelationshipWeights.Trust,
            new RumorParameters { HopDecay = 0.8f, TrustFloor = 0.1f });

        Assert.True(accepted);
    }

    [Fact]
    public void MaxRumorsPerNpc_NegativeValue_ThrowsAndPreservesLimit()
    {
        // C-02: отрицательный лимит запрещён контрактом: ArgumentOutOfRangeException,
        // ранее установленный лимит сохраняется.
        var (engine, _) = CreateStand();
        engine.MaxRumorsPerNpc = 3;

        Assert.Throws<ArgumentOutOfRangeException>(() => engine.MaxRumorsPerNpc = -1);
        Assert.Equal(3, engine.MaxRumorsPerNpc);
    }

    [Fact]
    public void MaxRumorsPerNpc_Zero_StoresNoKnowledgeOrKnowledgeEdge()
    {
        // C-02, семантика нуля (существующее поведение, фиксируется стражем): 0 — «не хранить
        // записей». Знание проходит принятие (ReceiveRumor возвращает true, алгоритм не
        // меняется), но вытеснение немедленно удаляет и запись хранилища, и ребро знания
        // в графе — рассинхрон «запись есть, ребра нет» не возникает.
        var (engine, graph) = CreateStand();
        engine.MaxRumorsPerNpc = 0;

        var item = new KnowledgeItem(1, 2, new ActionKnowledge(1, Hit.Value, 2), certainty: 1f, sourceId: 1, time: 0f);
        Assert.True(engine.ReceiveRumor(3, item, time: 0f));

        Assert.Empty(engine.RumorsOf(3));
        var owner = graph.GetNode(3)!;
        Assert.DoesNotContain(graph.GetEdges(owner, graph.GetNode(1)!, graph.GetNode(2)!),
            e => e.Relationship is ActionKnowledge);
    }
}
