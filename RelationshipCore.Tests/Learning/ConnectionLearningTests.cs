using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;

namespace RelationshipCore.Tests.Learning;

public class ConnectionLearningTests
{
    [Fact]
    public void Learn_NoExistingKnowledge_AdoptsReceivedConnection()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        var received = new Edge(bob, charlie, new SocialRelation(liking: 0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f));

        bool adopted = ConnectionLearning.Learn(graph, alice, received, RelationshipWeights.SocialRelation);

        Assert.True(adopted);
        var stored = graph.GetNodeEdge(alice, bob, charlie);
        Assert.NotNull(stored);
        Assert.NotSame(received, stored);
        Assert.Equal(((SocialRelation)received.Relationship).Liking, ((SocialRelation)stored.Relationship).Liking, precision: 5);
    }

    [Fact]
    public void Learn_StoresAsIndirectEdge_WhenLearnerIsThirdParty()
    {
        // Дисс. О'Коннора, раздел 3.1.1: Alice узнаёт о (возможно, неточном) отношении Tom->Charles
        // — это косвенное ребро у Alice, не прямое, и не обязано совпадать с реальным.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var tom = new Node(2);
        var charles = new Node(3);
        var received = new Edge(tom, charles, new SocialRelation(liking: 0.8f, dominance: 0f, familiarity: 0f, solidarity: 0f));

        ConnectionLearning.Learn(graph, alice, received, RelationshipWeights.SocialRelation);

        Assert.Single(graph.GetIndirectEdges(alice));
        Assert.Empty(graph.GetDirectEdges(alice));
    }

    [Fact]
    public void Learn_ReceivedStrongerThanExisting_ReplacesIt()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);

        var weak = new Edge(bob, charlie, new SocialRelation(liking: 0.1f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        graph.AddEdge(alice, weak);

        var strong = new Edge(bob, charlie, new SocialRelation(liking: -0.9f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        bool adopted = ConnectionLearning.Learn(graph, alice, strong, RelationshipWeights.SocialRelation);

        Assert.True(adopted);
        var current = (SocialRelation)graph.GetNodeEdge(alice, bob, charlie)!.Relationship;
        Assert.Equal(-0.9f, current.Liking);
    }

    [Fact]
    public void Learn_ReceivedWeakerThanExisting_KeepsExisting()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);

        var strong = new Edge(bob, charlie, new SocialRelation(liking: -0.9f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        graph.AddEdge(alice, strong);

        var weak = new Edge(bob, charlie, new SocialRelation(liking: 0.1f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        bool adopted = ConnectionLearning.Learn(graph, alice, weak, RelationshipWeights.SocialRelation);

        Assert.False(adopted);
        var current = (SocialRelation)graph.GetNodeEdge(alice, bob, charlie)!.Relationship;
        Assert.Equal(-0.9f, current.Liking);
    }

    [Fact]
    public void Learn_DoesNotShareEdgeInstanceWithSender()
    {
        // E2-B5: Learn всегда копирует ребро, чтобы отправитель и получатель не делили один экземпляр.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        var received = new Edge(bob, charlie, new SocialRelation(liking: 0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f));

        ConnectionLearning.Learn(graph, alice, received, RelationshipWeights.SocialRelation);

        var stored = graph.GetNodeEdge(alice, bob, charlie);
        Assert.NotSame(received, stored);
    }

    [Fact]
    public void Learn_MutatingSenderEdgeAfterwards_DoesNotAffectLearner()
    {
        // E2-B5: изменение ребра отправителя после передачи не должно влиять на знание получателя.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        var received = new Edge(bob, charlie, new SocialRelation(liking: 0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f));

        ConnectionLearning.Learn(graph, alice, received, RelationshipWeights.SocialRelation);

        // Мутируем исходный экземпляр (в реальности отправитель делает это со своим ребром).
        received.Relationship = new SocialRelation(liking: -0.9f, dominance: 0f, familiarity: 0f, solidarity: 0f);

        var stored = graph.GetNodeEdge(alice, bob, charlie)!.Relationship as SocialRelation;
        Assert.Equal(0.6f, stored!.Liking, precision: 5);
    }

    [Fact]
    public void Learn_ReceivedEqualWeightToExisting_KeepsExisting()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);

        var first = new Edge(bob, charlie, new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        graph.AddEdge(alice, first);

        var sameWeight = new Edge(bob, charlie, new SocialRelation(liking: -0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        bool adopted = ConnectionLearning.Learn(graph, alice, sameWeight, RelationshipWeights.SocialRelation);

        Assert.False(adopted);
        var current = (SocialRelation)graph.GetNodeEdge(alice, bob, charlie)!.Relationship;
        Assert.Equal(0.5f, current.Liking);
    }

    [Fact]
    public void Learn_ViaConnectionMessage_DelegatesToEdgeOverload()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        var received = new Edge(bob, charlie, new SocialRelation(liking: 0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f));

        bool adopted = ConnectionLearning.Learn(graph, alice, new ConnectionMessage(received), RelationshipWeights.SocialRelation);

        Assert.True(adopted);
        var stored = graph.GetNodeEdge(alice, bob, charlie);
        Assert.NotNull(stored);
        Assert.NotSame(received, stored);
        Assert.Equal(((SocialRelation)received.Relationship).Liking, ((SocialRelation)stored.Relationship).Liking, precision: 5);
    }

    [Fact]
    public void RelationshipWeights_SocialRelation_SumsAbsoluteMagnitudes()
    {
        var relation = new SocialRelation(liking: -0.5f, dominance: 0.3f, familiarity: 0.2f, solidarity: 0.1f);

        float weight = RelationshipWeights.SocialRelation(relation);

        Assert.Equal(1.1f, weight, precision: 3);
    }

    [Fact]
    public void ComputeTrust_ClampedToOne()
    {
        // Custom weight возвращает 10 для отношения learner->source; без clamp trust был бы 2.5.
        // Проверяем косвенно: existing (известная сила 10) сильнее received (вес 5), но без
        // clamp receivedWeight = 5 * 2.5 = 12.5 > 10 — принялось бы. С clamp trust=1 — отклоняется.
        // Сила передаётся явно: у ребра без записи о слухе нет метаданных, и базой была бы
        // weight × TrustFloor = 0 (R4-C5).
        var graph = new DeepGraph();
        var learner = new Node(1);
        var source = new Node(2);
        var from = new Node(3);
        var to = new Node(4);
        graph.AddNode(learner);
        graph.AddNode(source);
        graph.AddNode(from);
        graph.AddNode(to);

        graph.AddDirectEdge(new Edge(learner, source, new SocialRelation(liking: 1f, dominance: 0f, familiarity: 0f, solidarity: 0f)));
        graph.AddEdge(learner, new Edge(from, to, new SocialRelation(liking: 1f, dominance: 0f, familiarity: 0f, solidarity: 0f)));

        var received = new KnowledgeItem(
            from.EntityId,
            to.EntityId,
            new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1f,
            source.EntityId,
            time: 0f);

        bool accepted = ConnectionLearning.LearnWithTrust(
            graph, learner, received, _ => 10f, RelationshipWeights.Trust, new RumorParameters { TrustFloor = 0f },
            existingStrength: 10f);

        Assert.False(accepted);
    }

    [Fact]
    public void LearnWithTrust_CustomWeight_DocumentedBehavior()
    {
        // Пользовательская весовая функция: отношение максимальной силы
        // (liking=1, dominance=1, familiarity=1, solidarity=1) даёт вес 4.
        // Доверие выводится из отношения learner → source через RelationshipWeights.Trust.
        // Слабый слух не вытесняет сильное знание с известной силой (existingStrength
        // передана явно — у ребра без записи о слухе нет метаданных, R4-C5).
        var graph = new DeepGraph();
        var learner = new Node(1);
        var source = new Node(2);
        var from = new Node(3);
        var to = new Node(4);
        graph.AddNode(learner);
        graph.AddNode(source);
        graph.AddNode(from);
        graph.AddNode(to);

        graph.AddDirectEdge(new Edge(learner, source, new SocialRelation(liking: 1f, dominance: 1f, familiarity: 1f, solidarity: 1f)));
        graph.AddEdge(learner, new Edge(from, to, new SocialRelation(liking: 0.9f, dominance: 0f, familiarity: 0f, solidarity: 0f)));

        var weakRumor = new KnowledgeItem(
            from.EntityId,
            to.EntityId,
            new SocialRelation(liking: -0.1f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1f,
            source.EntityId,
            time: 0f);

        float CustomWeight(IRelationship r) =>
            r is SocialRelation sr
                ? MathF.Abs(sr.Liking) + MathF.Abs(sr.Dominance) + sr.Familiarity + sr.Solidarity
                : 0f;

        bool accepted = ConnectionLearning.LearnWithTrust(
            graph, learner, weakRumor, CustomWeight, RelationshipWeights.Trust, new RumorParameters { TrustFloor = 0.1f },
            existingStrength: 0.9f);

        Assert.False(accepted);
        var current = (SocialRelation)graph.GetNodeEdge(learner, from, to)!.Relationship;
        Assert.Equal(0.9f, current.Liking);
    }
}
