using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

public class RumorEngineTests
{
    private static readonly ActionId Arrest = new(1);
    private static readonly RumorParameters Parameters = new() { HopDecay = 0.8f, TrustFloor = 0.1f };

    [Fact]
    public void ReceiveRumor_StoresOnlyAccepted()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);

        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(1);

        var acceptedRumor = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.9f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);

        var rejectedRumor = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.05f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);

        // Alice сначала принимает сильное знание.
        Assert.True(engine.ReceiveRumor(1, acceptedRumor, time: 0f, Parameters));
        // Слабое противоречащее знание отвергается.
        Assert.False(engine.ReceiveRumor(1, rejectedRumor, time: 1f, Parameters));

        var rumors = engine.RumorsOf(1);
        Assert.Single(rumors);
        Assert.Equal(0.9f, ((SocialRelation)rumors[0].Relationship).Liking);
    }

    [Fact]
    public void RelayRumor_ChainDegradesAcrossHops()
    {
        var graph = new DeepGraph();
        var a = new Node(1);
        var b = new Node(2);
        var c = new Node(3);
        graph.AddNode(a);
        graph.AddNode(b);
        graph.AddNode(c);

        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        engine.RegisterNpc(3);

        // Узлы доверяют друг другу — у всех нейтральные SocialRelation, доверие = TrustFloor.
        // Чтобы цепочка принималась, используем очень сильное отношение в слухе.
        var original = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.99f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 1,
            time: 0f);

        // A знает слух как очевидец; теперь может передать B.
        Assert.True(engine.ReceiveRumor(1, original, time: 0f, Parameters));
        // A → B
        Assert.True(engine.RelayRumor(1, 2, original, time: 1f, Parameters));
        // B → C
        Assert.True(engine.RelayRumor(2, 3, engine.RumorsOf(2)[0], time: 2f, Parameters));

        var rumorsAtC = engine.RumorsOf(3);
        Assert.Single(rumorsAtC);
        Assert.Equal(0.64f, rumorsAtC[0].Certainty, precision: 5);
        Assert.Equal(2, rumorsAtC[0].SourceId); // источник у C — B (предыдущий хоп)
    }

    [Fact]
    public void ReceiveRumor_SamePairAndType_ReplacesPreviousItem()
    {
        var graph = new DeepGraph();
        var a = new Node(1);
        var b = new Node(2);
        var c = new Node(3);
        graph.AddNode(a);
        graph.AddNode(b);
        graph.AddNode(c);

        var engine = new SocialDynamicsEngine(graph, new ActionDictionary());
        engine.RegisterNpc(1);

        var first = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 0.5f,
            sourceId: 2,
            time: 0f);
        var second = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.9f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 2,
            time: 1f);

        Assert.True(engine.ReceiveRumor(1, first, time: 0f, Parameters));
        Assert.True(engine.ReceiveRumor(1, second, time: 1f, Parameters));

        var rumors = engine.RumorsOf(1);
        Assert.Single(rumors);
        Assert.Equal(0.9f, ((SocialRelation)rumors[0].Relationship).Liking);
    }

    [Fact]
    public void RelayRumor_TellerDoesNotKnowIt_Fails()
    {
        var graph = new DeepGraph();
        var a = new Node(1);
        var b = new Node(2);
        var c = new Node(3);
        graph.AddNode(a);
        graph.AddNode(b);
        graph.AddNode(c);

        var engine = new SocialDynamicsEngine(graph, new ActionDictionary());
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);

        var foreign = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.9f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 99,
            time: 0f);

        Assert.False(engine.RelayRumor(1, 2, foreign, time: 1f, Parameters));
    }

    [Fact]
    public void RelayRumor_ByPairLookup_UsesCurrentItem()
    {
        var graph = new DeepGraph();
        var a = new Node(1);
        var b = new Node(2);
        var c = new Node(3);
        graph.AddNode(a);
        graph.AddNode(b);
        graph.AddNode(c);

        var engine = new SocialDynamicsEngine(graph, new ActionDictionary());
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        engine.RegisterNpc(3);

        var original = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.99f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 1,
            time: 0f);

        // Teller 1 должен владеть слухом до ретрансляции (E2-B6: валидация владения).
        Assert.True(engine.ReceiveRumor(1, original, time: 0f, Parameters));
        Assert.True(engine.RelayRumor(1, 2, original, time: 1f, Parameters));
        Assert.True(engine.RelayRumor(2, 3, fromId: 2, toId: 3, typeof(SocialRelation), time: 2f, Parameters));

        var rumorsAtC = engine.RumorsOf(3);
        Assert.Single(rumorsAtC);
        Assert.Equal(0.64f, rumorsAtC[0].Certainty, precision: 5);
        Assert.Equal(2, rumorsAtC[0].SourceId);
    }

    [Fact]
    public void Rumors_ExceedingCap_EvictsOldest()
    {
        var graph = new DeepGraph();
        var engine = new SocialDynamicsEngine(graph, new ActionDictionary());
        engine.RegisterNpc(1);
        engine.MaxRumorsPerNpc = 3;
        // ReceiveRumor требует, чтобы узел learner'а присутствовал в графе.
        graph.AddNode(new Node(1));

        for (int i = 0; i < 5; i++)
        {
            // LearnWithTrust требует в графе и источник, и цель отношения (fromId, toId).
            graph.AddNode(new Node(i + 2));
            graph.AddNode(new Node(i + 3));
            var rumor = new KnowledgeItem(
                fromId: i + 2,
                toId: i + 3,
                new SocialRelation(liking: 0.9f, dominance: 0f, familiarity: 0f, solidarity: 0f),
                certainty: 1.0f,
                sourceId: i + 2,
                time: i);
            Assert.True(engine.ReceiveRumor(1, rumor, time: i, Parameters));
        }

        var rumors = engine.RumorsOf(1);
        Assert.Equal(3, rumors.Count);
        Assert.DoesNotContain(rumors, r => r.FromId == 2);
        Assert.DoesNotContain(rumors, r => r.FromId == 3);
        Assert.Contains(rumors, r => r.FromId == 4);
        Assert.Contains(rumors, r => r.FromId == 5);
        Assert.Contains(rumors, r => r.FromId == 6);
    }

    [Fact]
    public void PerceiveRumor_TriggersEmotionWithCertainty()
    {
        var graph = new DeepGraph();
        var perceiver = new Node(1);
        var agent = new Node(2);
        var patient = new Node(3);
        graph.AddNode(perceiver);
        graph.AddNode(agent);
        graph.AddNode(patient);

        var actions = new ActionDictionary();
        actions.SetEffect(Arrest, -0.8f);
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(1);

        var state = engine.GetState(1);
        state.Appraisal.SetAttitude(3, 0.9f); // perceiver положительно относится к patient

        const float certainty = 0.8f;
        var rumor = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new ActionCarryingRelationship(2, Arrest, 3),
            certainty: certainty,
            sourceId: 2,
            time: 0f);

        engine.PerceiveRumor(1, rumor, time: 0f, Parameters);

        // Сравниваем с прямым вызовом Perceive события Occurred с той же certainty (R4-C4).
        var directEngine = CreateDirectEngine();
        directEngine.Perceive(1, new GameEvent(2, Arrest, 3, EventStatus.Occurred, certainty), time: 0f);

        Assert.Equal(directEngine.GetState(1).Emotions[EmotionKind.Distress], engine.GetState(1).Emotions[EmotionKind.Distress], precision: 5);
        Assert.True(engine.GetState(1).Emotions[EmotionKind.Distress] > 0f);
    }

    [Fact]
    public void PerceiveRumor_Rejected_NoEmotion()
    {
        var graph = new DeepGraph();
        var perceiver = new Node(1);
        var agent = new Node(2);
        var patient = new Node(3);
        graph.AddNode(perceiver);
        graph.AddNode(agent);
        graph.AddNode(patient);

        var actions = new ActionDictionary();
        actions.SetEffect(Arrest, -0.8f);
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(1);
        engine.GetState(1).Appraisal.SetAttitude(3, 0.9f);

        // Сначала принимаем сильное знание — оно запишет ребро.
        var strong = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new ActionCarryingRelationship(2, Arrest, 3),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);
        engine.PerceiveRumor(1, strong, time: 0f, Parameters);

        var emotionsAfterStrong = engine.GetState(1).Emotions;

        // Теперь слабый слух от ненадёжного источника с ActionCarrying — должен отвергнуться.
        var weak = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new ActionCarryingRelationship(2, Arrest, 3),
            certainty: 0.2f,
            sourceId: 2,
            time: 1f);
        engine.PerceiveRumor(1, weak, time: 1f, Parameters);

        // Эмоции не должны измениться после отвергнутого слуха (time 1, но decay не влияет,
        // т.к. не прошло время, а новый триггер отвергнут).
        Assert.Equal(emotionsAfterStrong[EmotionKind.Distress], engine.GetState(1).Emotions[EmotionKind.Distress], precision: 5);
    }

    [Fact]
    public void PerceiveRumor_NonActionCarrying_OnlyGraph()
    {
        var graph = new DeepGraph();
        var perceiver = new Node(1);
        var source = new Node(2);
        var target = new Node(3);
        graph.AddNode(perceiver);
        graph.AddNode(source);
        graph.AddNode(target);

        var engine = new SocialDynamicsEngine(graph, new ActionDictionary());
        engine.RegisterNpc(1);

        var rumor = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.8f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);

        engine.PerceiveRumor(1, rumor, time: 0f, Parameters);

        Assert.NotNull(graph.GetNodeEdge(perceiver, source, target));
        // Эмоции не тронуты, т.к. SocialRelation не реализует IActionCarrying.
        Assert.Equal(EmotionVector.Zero, engine.GetState(1).Emotions);
    }

    private static SocialDynamicsEngine CreateDirectEngine()
    {
        var graph = new DeepGraph();
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddNode(new Node(3));

        var actions = new ActionDictionary();
        actions.SetEffect(Arrest, -0.8f);
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(1);
        engine.GetState(1).Appraisal.SetAttitude(3, 0.9f);
        return engine;
    }
}
