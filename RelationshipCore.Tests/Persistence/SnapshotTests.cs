using System.Text.Json;
using System.Text.RegularExpressions;
using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Groups;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Persistence;

public class SnapshotTests
{
    private static readonly ActionId Arrest = new(1);
    private static readonly ActionId OfferCoffee = new(2);
    private static readonly ActionId RecallKidnapping = new(3);

    private sealed class NamedRelationshipSerializer : IRelationshipSerializer<NamedRelationship>
    {
        public NamedRelationship Read(JsonElement element) =>
            new NamedRelationship(element.GetProperty("name").GetString()!);

        public void WritePayload(Utf8JsonWriter writer, NamedRelationship relationship, JsonSerializerOptions options) =>
            writer.WriteString("name", relationship.Type);
    }

    private static RelationshipSerializerRegistry CreateRegistry()
    {
        var registry = new RelationshipSerializerRegistry();
        registry.Register("Named", new NamedRelationshipSerializer());
        registry.Register("ActionCarrying", new ActionCarryingRelationship.Serializer());
        return registry;
    }

    private static SocialDynamicsEngine CreateTestStand(out DeepGraph graph, out Node alice, out Node bob, out Node carol, out Node group)
    {
        graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Arrest, -0.8f);
        actions.SetEffect(OfferCoffee, 0.4f);
        actions.SetEffect(RecallKidnapping, -0.9f);

        var engine = new SocialDynamicsEngine(graph, actions);

        // 4 узла: 3 NPC (один нейротик), 1 группа.
        alice = new Node(1);
        bob = new Node(2);
        carol = new Node(3);
        group = new Node(100);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(carol);
        graph.AddNode(group);

        var aliceState = engine.RegisterNpc(1, new Personality(extraversion: 0.2f, neuroticism: 0.7f));
        var bobState = engine.RegisterNpc(2);
        engine.RegisterNpc(3);

        // Прямое SocialRelation + MemberRelationship между одной парой (WideEdge).
        // SocialRelation-рёбра — HistoryEdge: после снятия ограничения ADR-011
        // (TASK_edge_lifecycle_core_rev4.md) Restore нормализует все SocialRelation
        // к HistoryEdge, и round-trip JSON стабилен только для нормализованной формы.
        graph.AddDirectEdge(new HistoryEdge(alice, bob, new SocialRelation(0.5f, -0.2f, 0.1f, 0.3f)));
        graph.AddDirectEdge(new Edge(alice, bob, MemberRelationship.Instance));

        // Прямое ребро к группе (членство).
        graph.AddDirectEdge(new Edge(alice, group, MemberRelationship.Instance));
        graph.AddDirectEdge(new Edge(bob, group, MemberRelationship.Instance));

        // Групповое отношение к Carol — для проверки наследования.
        graph.AddDirectEdge(new HistoryEdge(group, carol, new SocialRelation(-0.6f, 0f, 0f, 0f)));

        // Косвенное ребро: Carol думает, что Alice -> Bob враги.
        graph.AddEdge(carol, new HistoryEdge(alice, bob, new SocialRelation(-0.9f, 0f, 0f, 0f)));

        // HistoryEdge: Bob -> Carol с историей.
        graph.AddDirectEdge(new HistoryEdge(bob, carol, new SocialRelation(0f, 0f, 0f, 0f)));
        engine.RegisterNpc(2); // уже зарегистрирован
        var burglar = bobState;
        burglar.Appraisal.SetAttitude(2, 0.9f);
        engine.Perceive(2, new GameEvent(3, Arrest, 2, dc: 0.8f), time: 0f);

        // Appraisal.
        aliceState.Appraisal.SetAttitude(2, 0.5f);
        aliceState.Appraisal.SetAttitude(3, -0.3f);
        aliceState.Appraisal.SetPraise(Arrest, -0.4f);
        bobState.Appraisal.SetAttitude(2, 0.9f);

        return engine;
    }

    [Fact]
    public void RoundTrip_StableJson()
    {
        var engine = CreateTestStand(out _, out _, out _, out _, out _);
        var registry = CreateRegistry();

        var snapshot = SnapshotMapper.Capture(engine);
        var jsonA = SnapshotJson.Serialize(snapshot, registry);
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(jsonA, registry));
        var jsonB = SnapshotJson.Serialize(SnapshotMapper.Capture(restored.Engine), registry);

        Assert.Equal(jsonA, jsonB);
    }

    [Fact]
    public void BehavioralEquivalence()
    {
        var engine = CreateBurglarScenario(out var graph, out var burglarNode, out var policemanNode);
        var registry = CreateRegistry();

        // Ветка A: прогон до t=1, снапшот, продолжение до t=2.
        engine.Perceive(1, new GameEvent(2, Arrest, 1, dc: 0.8f), time: 0f);
        engine.Perceive(1, new GameEvent(2, OfferCoffee, 1, dc: 0.6f), time: 1f);

        var snapshot = SnapshotMapper.Capture(engine);
        var json = SnapshotJson.Serialize(snapshot, registry);

        engine.Perceive(1, new GameEvent(2, RecallKidnapping, 1, dc: 1f), time: 2f);
        var branchA = CaptureState(engine, graph);

        // Ветка B: восстановление из снапшота, продолжение с теми же событиями.
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json, registry));
        restored.Engine.Perceive(1, new GameEvent(2, RecallKidnapping, 1, dc: 1f), time: 2f);
        var branchB = CaptureState(restored.Engine, restored.Graph);

        AssertEquivalent(branchA, branchB);
    }

    [Fact]
    public void IndirectEdges_Preserved()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        var alice = new Node(1);
        var bob = new Node(2);
        var carol = new Node(3);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(carol);

        graph.AddEdge(carol, new Edge(alice, bob, new SocialRelation(-0.7f, 0f, 0f, 0f)));

        var registry = CreateRegistry();
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine), registry), registry));

        var indirect = restored.Graph.GetIndirectEdges(restored.Graph.GetNode(3)!).Single();
        var relation = (SocialRelation)indirect.Relationship;
        Assert.Equal(-0.7f, relation.Liking, 4);
        Assert.Equal(1, indirect.From.EntityId);
        Assert.Equal(2, indirect.To.EntityId);
    }

    [Fact]
    public void MemberEdges_AndGroups_Preserved()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        var alice = new Node(1);
        var bob = new Node(2);
        var group = new Node(100);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(group);
        graph.AddDirectEdge(new Edge(alice, group, MemberRelationship.Instance));
        graph.AddDirectEdge(new Edge(bob, group, MemberRelationship.Instance));
        graph.AddDirectEdge(new Edge(group, alice, new SocialRelation(-0.5f, 0f, 0f, 0f)));

        var registry = CreateRegistry();
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine), registry), registry));

        var members = GroupRelations.MembersOf(restored.Graph, restored.Graph.GetNode(100)!);
        Assert.Equal(2, members.Count);
        Assert.Contains(members, n => n.EntityId == 1);
        Assert.Contains(members, n => n.EntityId == 2);

        var hostilePattern = new SocialRelationPattern { Liking = new FloatRange(-1f, -0.1f) };
        // Этот тест проверяет сохранение объективной структуры группы, а не субъективное знание
        // члена, поэтому используется KnowledgeSource.Objective.
        Assert.True(GroupRelations.HasInheritedRelationship(
            restored.Graph,
            restored.Graph.GetNode(1)!,
            restored.Graph.GetNode(1)!,
            hostilePattern,
            KnowledgeSource.Objective));
    }

    [Fact]
    public void WideEdge_Preserved()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        var alice = new Node(1);
        var bob = new Node(2);
        graph.AddNode(alice);
        graph.AddNode(bob);

        var social = new SocialRelation(0.5f, -0.2f, 0.1f, 0.3f);
        graph.AddDirectEdge(new Edge(alice, bob, social));
        graph.AddDirectEdge(new Edge(alice, bob, MemberRelationship.Instance));

        var registry = CreateRegistry();
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine), registry), registry));

        var socialEdge = restored.Graph.GetEdge<SocialRelation>(restored.Graph.GetNode(1)!, restored.Graph.GetNode(2)!);
        var memberEdge = restored.Graph.GetEdge<MemberRelationship>(restored.Graph.GetNode(1)!, restored.Graph.GetNode(2)!);

        Assert.NotNull(socialEdge);
        Assert.NotNull(memberEdge);
        Assert.True(socialEdge!.Relationship.Matches(social));
        Assert.Same(MemberRelationship.Instance, memberEdge!.Relationship);
    }

    [Fact]
    public void HistoryEdge_Preserved()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Arrest, -0.8f);
        var engine = new SocialDynamicsEngine(graph, actions);
        var alice = new Node(1);
        var bob = new Node(2);
        graph.AddNode(alice);
        graph.AddNode(bob);
        engine.RegisterNpc(1);
        var burglar = engine.RegisterNpc(2);
        burglar.Appraisal.SetAttitude(2, 0.9f);

        graph.AddDirectEdge(new HistoryEdge(alice, bob, new SocialRelation(0f, 0f, 0f, 0f)));
        engine.Perceive(1, new GameEvent(2, Arrest, 1, dc: 0.8f), time: 0f);

        var before = graph.GetEdge(alice, bob);
        Assert.IsType<HistoryEdge>(before);
        var beforeHistory = (HistoryEdge)before!;
        Assert.Equal(2, beforeHistory.Count);

        var registry = CreateRegistry();
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine), registry), registry));

        var after = restored.Graph.GetEdge(restored.Graph.GetNode(1)!, restored.Graph.GetNode(2)!);
        Assert.IsType<HistoryEdge>(after);
        var afterHistory = (HistoryEdge)after!;
        Assert.Equal(2, afterHistory.Count);
        Assert.True(beforeHistory.History[0].Matches(afterHistory.History[0]));
        Assert.True(beforeHistory.History[1].Matches(afterHistory.History[1]));

        // Следующий апдейт дописывает историю, а не затирает.
        restored.Engine.Perceive(1, new GameEvent(2, Arrest, 1, dc: 0.5f), time: 1f);
        Assert.Equal(3, afterHistory.Count);
    }

    [Fact]
    public void UnknownDiscriminator_ThrowsInformative()
    {
        const string json = """
        {
          "version": 1,
          "nodeIds": [1, 2, 3],
          "edges": [
            {
              "ownerId": 3,
              "fromId": 1,
              "toId": 2,
              "isHistory": false,
              "relationships": [{ "type": "UnknownType", "x": 1 }]
            }
          ],
          "npcs": [],
          "actions": []
        }
        """;

        var ex = Assert.Throws<NotSupportedException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("UnknownType", ex.Message);
        Assert.Contains("owner=3", ex.Message);
        Assert.Contains("from=1", ex.Message);
        Assert.Contains("to=2", ex.Message);
    }

    [Fact]
    public void UnsupportedVersion_Throws()
    {
        var engine = CreateTestStand(out _, out _, out _, out _, out _);
        var registry = CreateRegistry();
        var json = Regex.Replace(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine), registry),
            "\"version\": \\d+",
            "\"version\": 99");

        var ex = Assert.Throws<NotSupportedException>(() => SnapshotJson.Deserialize(json, registry));
        Assert.Contains("99", ex.Message);
    }

    [Fact]
    public void FloatRoundTrip()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        var a = new Node(1);
        var b = new Node(2);
        graph.AddNode(a);
        graph.AddNode(b);

        var value = 0.1f * 0.7f;
        graph.AddDirectEdge(new Edge(a, b, new SocialRelation(value, value, 0f, value)));

        var registry = CreateRegistry();
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine), registry), registry));

        var relation = (SocialRelation)restored.Graph.GetEdge(restored.Graph.GetNode(1)!, restored.Graph.GetNode(2)!)!.Relationship;
        Assert.Equal(value, relation.Liking);
        Assert.Equal(value, relation.Dominance);
        Assert.Equal(value, relation.Solidarity);
    }

    [Fact]
    public void CustomRelationship_RoundTrips()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        var a = new Node(1);
        var b = new Node(2);
        graph.AddNode(a);
        graph.AddNode(b);

        var custom = new NamedRelationship("ALLY");
        graph.AddDirectEdge(new Edge(a, b, custom));

        var registry = CreateRegistry();
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine), registry), registry));

        var edge = restored.Graph.GetEdge(restored.Graph.GetNode(1)!, restored.Graph.GetNode(2)!);
        Assert.NotNull(edge);
        Assert.True(edge!.Relationship.Matches(custom));
        Assert.IsType<NamedRelationship>(edge.Relationship);
        Assert.Equal("ALLY", ((NamedRelationship)edge.Relationship).Type);
    }

    [Fact]
    public void EmptyState_RoundTrips()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);

        var registry = CreateRegistry();
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine), registry), registry));

        Assert.Empty(restored.Graph.Nodes);
        Assert.Empty(restored.Engine.GetNpcsOrdered());
        Assert.Equal(0f, restored.Actions.GetEffect(new ActionId(1)));
    }

    [Fact]
    public void Snapshot_RumorsRoundTrip()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);

        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        engine.RegisterNpc(3);

        // Сильные слухи, чтобы точно принялись даже с низким доверием.
        var rumorA = new KnowledgeItem(
            2, 3,
            new SocialRelation(0.9f, 0f, 0f, 0f),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);
        var rumorB = new KnowledgeItem(
            2, 3,
            new ActionCarryingRelationship(2, Arrest, 3),
            certainty: 0.8f,
            sourceId: 2,
            time: 1f);

        engine.ReceiveRumor(1, rumorA, time: 0f);
        engine.ReceiveRumor(1, rumorB, time: 1f);

        var registry = CreateRegistry();
        var json = SnapshotJson.Serialize(SnapshotMapper.Capture(engine), registry);
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json, registry));

        var rumors = restored.Engine.RumorsOf(1);
        Assert.Equal(2, rumors.Count);

        var restoredA = rumors.First(r => r.Relationship is SocialRelation);
        Assert.Equal(1.0f, restoredA.Certainty);
        Assert.Equal(2, restoredA.SourceId);
        Assert.Equal(0f, restoredA.Time);
        Assert.Equal(0.9f, ((SocialRelation)restoredA.Relationship).Liking, precision: 5);

        var restoredB = rumors.First(r => r.Relationship is ActionCarryingRelationship);
        Assert.Equal(0.8f, restoredB.Certainty);
        Assert.Equal(2, restoredB.SourceId);
        Assert.Equal(1f, restoredB.Time);
        var actionRelation = (ActionCarryingRelationship)restoredB.Relationship;
        Assert.Equal(2, actionRelation.AgentId);
        Assert.Equal(Arrest.Value, actionRelation.Action.Value);
        Assert.Equal(3, actionRelation.PatientId);
    }

    [Fact]
    public void Snapshot_EventsRoundTrip()
    {
        var engine = CreateTestStand(out _, out _, out _, out _, out _);
        var events = new[]
        {
            new EventSnapshot(3, 1, 1, 2, 1.0f, 0.0f),
            new EventSnapshot(2, 3, 2, 1, 0.5f, 1.5f),
        };

        var registry = CreateRegistry();
        var json = SnapshotJson.Serialize(SnapshotMapper.Capture(engine, events), registry);
        Assert.Contains("\"events\"", json);
        Assert.Contains("\"perceiverId\": 3", json);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json, registry));

        Assert.Equal(2, restored.Events.Count);
        var first = restored.Events[0];
        Assert.Equal(3, first.PerceiverId);
        Assert.Equal(1, first.AgentId);
        Assert.Equal(1, first.ActionId);
        Assert.Equal(2, first.PatientId);
        Assert.Equal(1.0f, first.Dc, precision: 5);
        Assert.Equal(0.0f, first.Time, precision: 5);
    }

    [Fact]
    public void Snapshot_Thresholds_RoundTrip()
    {
        var engine = CreateTestStand(out _, out _, out _, out _, out _);
        engine.Thresholds = new EmotionThresholds(activation: 0.25f, saturation: 0.75f);

        var registry = CreateRegistry();
        var json = SnapshotJson.Serialize(SnapshotMapper.Capture(engine), registry);
        Assert.Contains("\"thresholds\"", json);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json, registry));
        Assert.Equal(0.25f, restored.Engine.Thresholds.Activation, precision: 5);
        Assert.Equal(0.75f, restored.Engine.Thresholds.Saturation, precision: 5);
    }

    [Fact]
    public void Snapshot_PreviousVersion_UsesDefaultThresholds()
    {
        const string v2Json = """
        {
          "version": 2,
          "nodeIds": [1, 2],
          "edges": [],
          "npcs": [],
          "actions": [],
          "rumors": []
        }
        """;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(v2Json));
        // Дефолтный порог активации — 0.2 начиная с этапа A (Ochs III-C-3).
        Assert.Equal(0.2f, restored.Engine.Thresholds.Activation, precision: 5);
        Assert.Equal(0.9f, restored.Engine.Thresholds.Saturation, precision: 5);
    }

    [Fact]
    public void Snapshot_EventStatus_RoundTrip()
    {
        var engine = CreateTestStand(out _, out _, out _, out _, out _);
        var events = new[]
        {
            new EventSnapshot(1, 2, 1, 3, 1f, 0f, EventStatus.Occurred, 1f),
            new EventSnapshot(1, 2, 1, 3, 0.5f, 1f, EventStatus.Prospective, 0.5f),
            new EventSnapshot(1, 2, 1, 3, 0f, 2f, EventStatus.Disconfirmed, 0f),
        };

        var registry = CreateRegistry();
        var json = SnapshotJson.Serialize(SnapshotMapper.Capture(engine, events), registry);
        Assert.Contains("\"status\"", json);
        Assert.Contains("\"certainty\"", json);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json, registry));
        Assert.Equal(3, restored.Events.Count);
        Assert.Contains(restored.Events, e => e.Status == EventStatus.Occurred && e.Certainty == 1f);
        Assert.Contains(restored.Events, e => e.Status == EventStatus.Prospective && e.Certainty == 0.5f);
        Assert.Contains(restored.Events, e => e.Status == EventStatus.Disconfirmed && e.Certainty == 0f);
    }

    [Fact]
    public void Snapshot_V3_WithoutStatus_BackwardCompatible()
    {
        const string v3Json = """
        {
          "version": 3,
          "nodeIds": [1, 2],
          "edges": [],
          "npcs": [],
          "actions": [],
          "rumors": [],
          "events": [
            { "perceiverId": 1, "agentId": 2, "actionId": 3, "patientId": 4, "dc": 1, "time": 0 },
            { "perceiverId": 1, "agentId": 2, "actionId": 3, "patientId": 4, "dc": 0.5, "time": 1 },
            { "perceiverId": 1, "agentId": 2, "actionId": 3, "patientId": 4, "dc": 0, "time": 2 }
          ]
        }
        """;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(v3Json));
        Assert.Equal(3, restored.Events.Count);
        Assert.Contains(restored.Events, e => e.Status == EventStatus.Occurred && e.Certainty == 1f);
        Assert.Contains(restored.Events, e => e.Status == EventStatus.Prospective && e.Certainty == 0.5f);
        Assert.Contains(restored.Events, e => e.Status == EventStatus.Disconfirmed && e.Certainty == 0f);
    }

    [Fact]
    public void Snapshot_V2_WithoutEvents_BackwardCompatible()
    {
        const string v2Json = """
        {
          "version": 2,
          "nodeIds": [1, 2],
          "edges": [],
          "npcs": [],
          "actions": [],
          "rumors": []
        }
        """;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(v2Json));
        Assert.Empty(restored.Events);
    }

    [Fact]
    public void Snapshot_V1_BackwardCompatible()
    {
        const string v1Json = """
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
          "npcs": [
            {
              "entityId": 1,
              "extraversion": 0,
              "neuroticism": 0,
              "emotions": [0,0,0,0,0,0,0,0,0,0],
              "lastUpdateTime": 0,
              "attitudes": [],
              "praises": []
            }
          ],
          "actions": []
        }
        """;

        var snapshot = SnapshotJson.Deserialize(v1Json);
        // E4-K8: v1-JSON не содержит поля rumors/events — тип теперь честно nullable,
        // Restore гарантирует non-null поведение (пустые коллекции) и не падает на NRE.
        Assert.Null(snapshot.Rumors);
        Assert.Null(snapshot.Events);

        var restored = SnapshotMapper.Restore(snapshot);
        Assert.Empty(restored.Engine.RumorsOf(1));
        Assert.Empty(restored.Events);
        Assert.Equal(2, restored.Graph.Nodes.Count);
        Assert.Single(restored.Engine.GetNpcsOrdered());
    }

    // ===== Вспомогательные методы =====

    private static SocialDynamicsEngine CreateBurglarScenario(out DeepGraph graph, out Node burglarNode, out Node policemanNode)
    {
        graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Arrest, -0.8f);
        actions.SetEffect(OfferCoffee, 0.4f);
        actions.SetEffect(RecallKidnapping, -0.9f);

        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);

        burglarNode = new Node(1);
        policemanNode = new Node(2);
        graph.AddNode(burglarNode);
        graph.AddNode(policemanNode);

        graph.AddCommonEdge(
            burglarNode, policemanNode,
            new SocialRelation(liking: -0.4f, dominance: -0.3f, familiarity: 0.1f, solidarity: 0f),
            SocialRelation.Neutral);

        engine.GetState(1).Appraisal.SetAttitude(1, 0.9f);

        return engine;
    }

    private static SimulationState CaptureState(SocialDynamicsEngine engine, DeepGraph graph)
    {
        var npcs = engine.GetNpcsOrdered()
            .Select(n => new NpcStateCapture(
                n.EntityId,
                n.Emotions,
                n.LastUpdateTime))
            .ToList();

        var relations = graph.Nodes
            .SelectMany(from => graph.GetDirectEdges(from)
                .Where(e => e.Relationship is SocialRelation)
                .Select(e => (From: from.EntityId, To: e.To.EntityId, Relation: (SocialRelation)e.Relationship)))
            .ToList();

        return new SimulationState(npcs, relations);
    }

    private static void AssertEquivalent(SimulationState a, SimulationState b)
    {
        Assert.Equal(a.Npcs.Count, b.Npcs.Count);
        foreach (var (npcA, npcB) in a.Npcs.Zip(b.Npcs.OrderBy(n => n.EntityId).ToList()))
        {
            Assert.Equal(npcA.EntityId, npcB.EntityId);
            Assert.Equal(npcA.LastUpdateTime, npcB.LastUpdateTime);
            foreach (EmotionKind kind in Enum.GetValues<EmotionKind>())
            {
                Assert.Equal(npcA.Emotions[kind], npcB.Emotions[kind], 4);
            }
        }

        Assert.Equal(a.Relations.Count, b.Relations.Count);
        foreach (var (relA, relB) in a.Relations.Zip(b.Relations.OrderBy(r => (r.From, r.To)).ToList()))
        {
            Assert.Equal(relA.From, relB.From);
            Assert.Equal(relA.To, relB.To);
            Assert.True(relA.Relation.Matches(relB.Relation));
        }
    }

    private sealed record NpcStateCapture(int EntityId, EmotionVector Emotions, float LastUpdateTime);
    private sealed record SimulationState(IReadOnlyList<NpcStateCapture> Npcs, IReadOnlyList<(int From, int To, SocialRelation Relation)> Relations);
}
