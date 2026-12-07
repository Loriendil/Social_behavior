using System.Globalization;
using System.IO;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Groups;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Persistence;

/// <summary>
/// Снапшот v13 (подэтап S1, ADR-020): round-trip трёх состояний MembershipBelief,
/// миграция v1–v12 (косвенные MemberRelationship и старые слухи → BelievedMember,
/// прямые остаются объективными, BelievedNotMember не создаётся), ворота версии,
/// обязательность поля isMember, фикстуры читаются.
/// </summary>
public class MembershipBeliefSnapshotTests
{
    private const int Knower = 1, Subject = 2, Group = 3;

    private static SocialDynamicsEngine CreateEngineWithBelief(bool? isMember)
    {
        var graph = new DeepGraph();
        var engine = new SocialDynamicsEngine(graph, new ActionDictionary());
        foreach (var id in new[] { Knower, Subject, Group })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        if (isMember.HasValue)
        {
            Assert.True(engine.KnowMembership(Knower, Subject, Group, isMember.Value, 1f, Knower, 0f));
        }

        return engine;
    }

    private static IRelationship? BeliefEdgeOf(SnapshotRestored restored)
    {
        var owner = restored.Graph.GetNode(Knower)!;
        return restored.Graph.GetNodeEdge(owner, restored.Graph.GetNode(Subject)!, restored.Graph.GetNode(Group)!, typeof(MembershipBelief))
            ?.Relationship;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoundTrip_MembershipBelief_PreservesBothValues(bool isMember)
    {
        var engine = CreateEngineWithBelief(isMember);

        var snapshot = SnapshotMapper.Capture(engine);
        // Версия поднята до 14 подэтапом S2 (roles/roleExpectations/activeAgentRole, ADR-021).
        Assert.Equal(14, snapshot.Version);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(snapshot)));

        var belief = Assert.IsType<MembershipBelief>(BeliefEdgeOf(restored));
        Assert.Equal(isMember, belief.IsMember);
        var item = Assert.Single(restored.Engine.RumorsOf(Knower));
        Assert.Equal(isMember, ((MembershipBelief)item.Relationship).IsMember);
        Assert.Equal(1f, item.Certainty, precision: 5);
    }

    [Fact]
    public void RoundTrip_UnknownState_NoBeliefCreated()
    {
        var engine = CreateEngineWithBelief(isMember: null);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(SnapshotMapper.Capture(engine))));

        Assert.Null(BeliefEdgeOf(restored));
        Assert.Empty(restored.Engine.RumorsOf(Knower));
    }

    [Fact]
    public void Migration_V12_IndirectMemberBecomesBelievedMember()
    {
        // v12: косвенный MemberRelationship (from != owner) и слух о MemberRelationship
        // мигрируют в MembershipBelief(true); прямые MemberRelationship остаются
        // объективными; BelievedNotMember не создаётся.
        const string json = """
        {
          "version": 12,
          "nodeIds": [1, 2, 3],
          "edges": [
            { "ownerId": 1, "fromId": 2, "toId": 3, "isHistory": false,
              "relationships": [ { "type": "Member" } ] },
            { "ownerId": 2, "fromId": 2, "toId": 3, "isHistory": false,
              "relationships": [ { "type": "Member" } ] }
          ],
          "npcs": [],
          "actions": [],
          "rumors": [
            { "ownerId": 1, "fromId": 2, "toId": 3,
              "relationship": { "type": "Member" },
              "certainty": 0.8, "sourceId": 4, "time": 5 }
          ]
        }
        """;

        var snapshot = SnapshotJson.Deserialize(json);
        var restored = SnapshotMapper.Restore(snapshot);
        var belief = Assert.IsType<MembershipBelief>(BeliefEdgeOf(restored));
        Assert.True(belief.IsMember);

        // Прямое ребро у самого субъекта 2 осталось объективным.
        Assert.NotNull(restored.Graph.GetEdge<MemberRelationship>(restored.Graph.GetNode(2)!, restored.Graph.GetNode(3)!));

        // Слух о MemberRelationship мигрировал с сохранением метаданных.
        var item = Assert.Single(restored.Engine.RumorsOf(1));
        var migrated = Assert.IsType<MembershipBelief>(item.Relationship);
        Assert.True(migrated.IsMember);
        Assert.Equal(0.8f, item.Certainty, precision: 5);
        Assert.Equal(4, item.SourceId);
        Assert.Equal(5f, item.Time, precision: 5);
    }

    [Fact]
    public void Deserialize_MembershipBeliefInV12_RejectedAsVersionGateViolation()
    {
        const string edgesGate = """
        {
          "version": 12,
          "nodeIds": [1, 2, 3],
          "edges": [
            { "ownerId": 1, "fromId": 2, "toId": 3, "isHistory": false,
              "relationships": [ { "type": "MembershipBelief", "isMember": true } ] }
          ],
          "npcs": [],
          "actions": []
        }
        """;
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(edgesGate));
        Assert.Contains("MembershipBelief", ex.Message);
        Assert.Contains("версии 13", ex.Message);

        const string rumorsGate = """
        {
          "version": 12,
          "nodeIds": [1, 2, 3],
          "edges": [],
          "npcs": [],
          "actions": [],
          "rumors": [
            { "ownerId": 1, "fromId": 2, "toId": 3,
              "relationship": { "type": "MembershipBelief", "isMember": false },
              "certainty": 0.8, "sourceId": 1, "time": 0 }
          ]
        }
        """;
        ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(rumorsGate));
        Assert.Contains("MembershipBelief", ex.Message);
        Assert.Contains("версии 13", ex.Message);
    }

    [Fact]
    public void Deserialize_V13MembershipBelief_Accepted()
    {
        const string json = """
        {
          "version": 13,
          "nodeIds": [1, 2, 3],
          "edges": [
            { "ownerId": 1, "fromId": 2, "toId": 3, "isHistory": false,
              "relationships": [ { "type": "MembershipBelief", "isMember": false } ] }
          ],
          "npcs": [],
          "actions": []
        }
        """;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json));
        var belief = Assert.IsType<MembershipBelief>(BeliefEdgeOf(restored));
        Assert.False(belief.IsMember);
    }

    [Fact]
    public void Deserialize_MembershipBeliefWithoutIsMember_Rejected()
    {
        // Обязательное булево поле: отсутствие и не-булево значение — повреждённый файл.
        const string missing = """
        {
          "version": 13,
          "nodeIds": [1, 2, 3],
          "edges": [
            { "ownerId": 1, "fromId": 2, "toId": 3, "isHistory": false,
              "relationships": [ { "type": "MembershipBelief" } ] }
          ],
          "npcs": [],
          "actions": []
        }
        """;
        Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(missing));

        const string wrongType = """
        {
          "version": 13,
          "nodeIds": [1, 2, 3],
          "edges": [
            { "ownerId": 1, "fromId": 2, "toId": 3, "isHistory": false,
              "relationships": [ { "type": "MembershipBelief", "isMember": "yes" } ] }
          ],
          "npcs": [],
          "actions": []
        }
        """;
        Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(wrongType));
    }

    [Fact]
    public void Deserialize_MembershipBeliefRumor_WithSentinelParticipants_Rejected()
    {
        string json = """
        {
          "version": 13,
          "nodeIds": [1, 2, 3],
          "edges": [],
          "npcs": [],
          "actions": [],
          "rumors": [
            { "ownerId": 1, "fromId": SENTINEL, "toId": 3,
              "relationship": { "type": "MembershipBelief", "isMember": true },
              "certainty": 0.8, "sourceId": 1, "time": 0 }
          ]
        }
        """.Replace("SENTINEL", GameEvent.NoAgent.ToString(CultureInfo.InvariantCulture));
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("участником MembershipBelief", ex.Message);
    }

    [Fact]
    public void Deserialize_LegacyFixtures_StillReadableAfterVersion13Bump()
    {
        foreach (var name in new[] { "snapshot_v2.json", "snapshot_v5.json", "snapshot_v6.json" })
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Persistence", "Fixtures", name);
            Assert.True(File.Exists(path), $"фикстура {name} отсутствует");

            var snapshot = SnapshotJson.DeserializeFromFile(path);
            var restored = SnapshotMapper.Restore(snapshot);
            Assert.NotNull(restored.Engine);
        }
    }

    [Fact]
    public void RoundTrip_Deterministic_BothBeliefValuesStableJson()
    {
        // Детерминизм: повторная сериализация одного состояния — байт-в-байт ( оба значения).
        foreach (bool isMember in new[] { true, false })
        {
            var engine = CreateEngineWithBelief(isMember);
            var json = SnapshotJson.Serialize(SnapshotMapper.Capture(engine));
            var engine2 = CreateEngineWithBelief(isMember);
            var json2 = SnapshotJson.Serialize(SnapshotMapper.Capture(engine2));
            Assert.Equal(json, json2);
        }
    }
}
