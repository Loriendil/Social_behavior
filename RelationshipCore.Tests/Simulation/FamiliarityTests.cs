using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

public class FamiliarityTests
{
    [Fact]
    public void TransferInformation_IncreasesFamiliarityOnly()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        engine.SetInitialRelation(2, 1, new SocialRelation(liking: 0.2f, dominance: 0.1f, familiarity: 0.1f, solidarity: 0.3f));

        engine.TransferInformation(1, 2, 0.5f, 0f);

        var relation = (SocialRelation)graph.GetEdge<SocialRelation>(graph.GetNode(2)!, graph.GetNode(1)!)!.Relationship;
        Assert.True(relation.Familiarity > 0.1f);
        Assert.Equal(0.2f, relation.Liking, precision: 5);
        Assert.Equal(0.1f, relation.Dominance, precision: 5);
        Assert.Equal(0.3f, relation.Solidarity, precision: 5);
    }

    [Fact]
    public void TransferInformation_ZeroConfidentiality_NoChange()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        engine.SetInitialRelation(2, 1, new SocialRelation(liking: 0f, dominance: 0f, familiarity: 0.2f, solidarity: 0f));

        engine.TransferInformation(1, 2, 0f, 0f);

        var relation = (SocialRelation)graph.GetEdge<SocialRelation>(graph.GetNode(2)!, graph.GetNode(1)!)!.Relationship;
        Assert.Equal(0.2f, relation.Familiarity, precision: 5);
    }

    [Fact]
    public void MaxDisclosureLevel_GrowsWithLiking()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        engine.SetInitialRelation(1, 2, new SocialRelation(liking: -1f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        float low = engine.MaxDisclosureLevel(1, 2);

        engine.SetInitialRelation(1, 2, new SocialRelation(liking: 1f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        float high = engine.MaxDisclosureLevel(1, 2);

        Assert.True(high > low);
        Assert.True(low >= 0f);
        Assert.True(high <= 1f);
    }
}
