using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;

namespace RelationshipCore.Tests.Learning;

public class RumorLearningTests
{
    private static readonly RumorParameters Parameters = new() { HopDecay = 0.8f, TrustFloor = 0.1f };

    [Fact]
    public void Relay_DegradesCertainty()
    {
        var item = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 1,
            time: 0f);

        var firstHop = item.ForRelay(newSourceId: 2, hopDecay: 0.8f, time: 1f);
        Assert.Equal(0.8f, firstHop.Certainty, precision: 5);
        Assert.Equal(2, firstHop.SourceId);

        var secondHop = firstHop.ForRelay(newSourceId: 3, hopDecay: 0.8f, time: 2f);
        Assert.Equal(0.64f, secondHop.Certainty, precision: 5);
        Assert.Equal(3, secondHop.SourceId);
    }

    [Fact]
    public void LearnWithTrust_AcceptsFromTrusted()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);

        // Alice → Bob: сильная дружба → высокое доверие.
        graph.AddDirectEdge(new Edge(alice, bob, new SocialRelation(0.8f, 0f, 0.5f, 0.5f)));

        var rumor = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 2, // Bob — источник
            time: 0f);

        bool adopted = ConnectionLearning.LearnWithTrust(graph, alice, rumor, RelationshipWeights.SocialRelation, Parameters);

        Assert.True(adopted);
        Assert.NotNull(graph.GetNodeEdge(alice, bob, charlie));
    }

    [Fact]
    public void LearnWithTrust_RejectsFromDistrusted()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);

        // Alice → Bob: нейтрально → доверие только полу TrustFloor.
        // У Alice уже есть сильное собственное знание о паре Bob→Charlie.
        graph.AddDirectEdge(new Edge(alice, bob, SocialRelation.Neutral));
        graph.AddEdge(alice, new Edge(bob, charlie, new SocialRelation(liking: 0.9f, dominance: 0f, familiarity: 0f, solidarity: 0f)));

        var rumor = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);

        bool adopted = ConnectionLearning.LearnWithTrust(graph, alice, rumor, RelationshipWeights.SocialRelation, Parameters);

        Assert.False(adopted);
        var current = (SocialRelation)graph.GetNodeEdge(alice, bob, charlie)!.Relationship;
        Assert.Equal(0.9f, current.Liking);
    }

    [Fact]
    public void OldLearnPath_StillWorks_WithoutTrust()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);

        var received = new Edge(bob, charlie, new SocialRelation(liking: 0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        bool adopted = ConnectionLearning.Learn(graph, alice, received, RelationshipWeights.SocialRelation);

        Assert.True(adopted);
        Assert.Same(received, graph.GetNodeEdge(alice, bob, charlie));
    }

    [Fact]
    public void LearnWithTrust_TrustFloorAllowsWeakSource()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);

        // Alice → Bob: нулевое отношение → raw trust = 0, но TrustFloor = 0.1.
        graph.AddDirectEdge(new Edge(alice, bob, SocialRelation.Neutral));

        // Очень сильное присланное знание, даже × 0.1 превышает отсутствующее собственное.
        var rumor = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.95f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);

        bool adopted = ConnectionLearning.LearnWithTrust(graph, alice, rumor, RelationshipWeights.SocialRelation, Parameters);

        Assert.True(adopted);
        var current = (SocialRelation)graph.GetNodeEdge(alice, bob, charlie)!.Relationship;
        Assert.Equal(0.95f, current.Liking);
    }
}
