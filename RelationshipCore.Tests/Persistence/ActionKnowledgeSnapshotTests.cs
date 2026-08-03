using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Persistence;

public class ActionKnowledgeSnapshotTests
{
    [Fact]
    public void Snapshot_ActionKnowledge_RoundTrip()
    {
        var graph = new DeepGraph();
        var engine = new SocialDynamicsEngine(graph, new ActionDictionary());

        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddNode(new Node(4));
        engine.RegisterNpc(2);

        var item = new KnowledgeItem(
            fromId: 1,
            toId: 2,
            new ActionKnowledge(agentId: 1, actionId: 1, patientId: 2),
            certainty: 0.8f,
            sourceId: 4,
            time: 0f);
        Assert.True(engine.ReceiveRumor(2, item, time: 0f));

        // Реестр по умолчанию — регистрация ActionKnowledge встроенная, не пользовательская.
        var json = SnapshotJson.Serialize(SnapshotMapper.Capture(engine));
        Assert.Contains("\"ActionKnowledge\"", json);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json));

        var rumor = Assert.Single(restored.Engine.RumorsOf(2));
        Assert.Equal(0.8f, rumor.Certainty, precision: 5);
        Assert.Equal(4, rumor.SourceId);
        var knowledge = Assert.IsType<ActionKnowledge>(rumor.Relationship);
        Assert.Equal(1, knowledge.AgentId);
        Assert.Equal(1, knowledge.ActionValue);
        Assert.Equal(2, knowledge.PatientId);
    }

    [Fact]
    public void Snapshot_V2_WithoutActionKnowledge_ReadsAsBefore()
    {
        // Снапшот версии 2, записанный до появления ActionKnowledge (только SocialRelation-слух):
        // регистрация нового дискриминатора аддитивна и не ломает старые файлы.
        const string v2Json = """
        {
          "version": 2,
          "nodeIds": [1, 2, 3],
          "edges": [],
          "npcs": [],
          "actions": [],
          "rumors": [
            {
              "ownerId": 1,
              "fromId": 2,
              "toId": 3,
              "relationship": { "type": "SocialRelation", "liking": 0.5, "dominance": 0, "familiarity": 0, "solidarity": 0 },
              "certainty": 0.8,
              "sourceId": 2,
              "time": 0
            }
          ]
        }
        """;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(v2Json));

        var rumor = Assert.Single(restored.Engine.RumorsOf(1));
        var relation = Assert.IsType<SocialRelation>(rumor.Relationship);
        Assert.Equal(0.5f, relation.Liking, precision: 5);
        Assert.Equal(0.8f, rumor.Certainty, precision: 5);
    }
}
