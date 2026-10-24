using System.IO;
using RelationshipCore.Dynamics;
using RelationshipCore.Learning;
using RelationshipCore.Persistence;

namespace RelationshipCore.Tests.Persistence;

/// <summary>
/// Явная валидация снапшота (§10 TASK_implementation_state_integrity_rev1.md): структура,
/// дубли, согласованность ActionKnowledge с координатами, версионные ворота, конечность
/// и диапазоны чисел. Ошибки — InvalidDataException с секцией и индексом записи.
/// </summary>
public class SnapshotValidationTests
{
    [Fact]
    public void Deserialize_BareVersion9_RejectedClearly()
    {
        // Исходный симптом §3 (для тогдашней версии 8): SnapshotJson.Deserialize("{\"version\":8}")
        // проходил, а Restore падал с низкоуровневым ArgumentNullException.
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize("{\"version\": 9}"));
        Assert.Contains("nodeIds", ex.Message);
    }

    [Fact]
    public void Deserialize_MissingNestedList_RejectedClearly()
    {
        const string json = """
        {
          "version": 9,
          "nodeIds": [1],
          "edges": [],
          "npcs": [
            { "entityId": 1, "extraversion": 0, "neuroticism": 0, "lastUpdateTime": 0, "attitudes": [], "praises": [] }
          ],
          "actions": []
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("emotions", ex.Message);
        Assert.Contains("entityId=1", ex.Message);
    }

    [Fact]
    public void Deserialize_DuplicateNodeIds_Rejected()
    {
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(
            "{\"version\": 9, \"nodeIds\": [1, 1], \"edges\": [], \"npcs\": [], \"actions\": []}"));
        Assert.Contains("nodeIds", ex.Message);
        Assert.Contains("1", ex.Message);
    }

    [Fact]
    public void Deserialize_NoAgentAsNodeId_Rejected()
    {
        // §10.7: служебные идентификаторы отклоняются при Restore, симметрично Capture.
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(
            $"{{\"version\": 9, \"nodeIds\": [{GameEvent.NoAgent}], \"edges\": [], \"npcs\": [], \"actions\": []}}"));
        Assert.Contains("nodeIds", ex.Message);
    }

    [Fact]
    public void Deserialize_EdgeToUnknownNode_Rejected()
    {
        const string json = """
        {
          "version": 9,
          "nodeIds": [1],
          "edges": [
            {
              "ownerId": 1, "fromId": 1, "toId": 2, "isHistory": false,
              "relationships": [ { "type": "ActionKnowledge", "agentId": 1, "actionId": 1, "patientId": 2 } ]
            }
          ],
          "npcs": [],
          "actions": []
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("edges", ex.Message);
    }

    [Fact]
    public void Deserialize_DuplicateEdgeWithSameKnowledgeKey_Rejected()
    {
        const string json = """
        {
          "version": 9,
          "nodeIds": [1, 2],
          "edges": [
            {
              "ownerId": 1, "fromId": 1, "toId": 2, "isHistory": false,
              "relationships": [ { "type": "ActionKnowledge", "agentId": 1, "actionId": 1, "patientId": 2 } ]
            },
            {
              "ownerId": 1, "fromId": 1, "toId": 2, "isHistory": false,
              "relationships": [ { "type": "ActionKnowledge", "agentId": 1, "actionId": 1, "patientId": 2 } ]
            }
          ],
          "npcs": [],
          "actions": []
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("ключом знания", ex.Message);
    }

    [Fact]
    public void Deserialize_TwoDifferentActionsOfSamePair_NotDuplicates()
    {
        // Контрпример: разные действия одной пары — РАЗНЫЕ ключи знания, а не дубли (§6).
        const string json = """
        {
          "version": 9,
          "nodeIds": [1, 2],
          "edges": [
            {
              "ownerId": 1, "fromId": 1, "toId": 2, "isHistory": false,
              "relationships": [ { "type": "ActionKnowledge", "agentId": 1, "actionId": 1, "patientId": 2 } ]
            },
            {
              "ownerId": 1, "fromId": 1, "toId": 2, "isHistory": false,
              "relationships": [ { "type": "ActionKnowledge", "agentId": 1, "actionId": 2, "patientId": 2 } ]
            }
          ],
          "npcs": [],
          "actions": []
        }
        """;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json));
        var owner = restored.Graph.GetNode(1)!;
        Assert.Equal(2, restored.Graph.GetEdges(owner).Count);
    }

    [Fact]
    public void Deserialize_ActionKnowledgeContradictingCoordinates_Rejected()
    {
        // §10.3: факт (agent=1, patient=3) противоречит координатам слуха (from=1, to=2).
        const string json = """
        {
          "version": 9,
          "nodeIds": [1, 2, 3],
          "edges": [],
          "npcs": [],
          "actions": [],
          "rumors": [
            {
              "ownerId": 2, "fromId": 1, "toId": 2,
              "relationship": { "type": "ActionKnowledge", "agentId": 1, "actionId": 1, "patientId": 3 },
              "certainty": 0.8, "sourceId": 1, "time": 0
            }
          ]
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("rumors", ex.Message);
        Assert.Contains("противоречит", ex.Message);
    }

    [Fact]
    public void Deserialize_DuplicateRumorSameKey_Rejected()
    {
        const string json = """
        {
          "version": 9,
          "nodeIds": [1, 2],
          "edges": [],
          "npcs": [],
          "actions": [],
          "rumors": [
            {
              "ownerId": 2, "fromId": 1, "toId": 2,
              "relationship": { "type": "SocialRelation", "liking": 0.5, "dominance": 0, "familiarity": 0, "solidarity": 0 },
              "certainty": 0.8, "sourceId": 1, "time": 0
            },
            {
              "ownerId": 2, "fromId": 1, "toId": 2,
              "relationship": { "type": "SocialRelation", "liking": 0.6, "dominance": 0, "familiarity": 0, "solidarity": 0 },
              "certainty": 0.9, "sourceId": 1, "time": 1
            }
          ]
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("rumors", ex.Message);
        Assert.Contains("дублирующийся", ex.Message);
    }

    [Fact]
    public void Deserialize_V5With24Emotions_Rejected()
    {
        // §10.4: версии 1–5 — ровно 10 эмоций.
        const string json = """
        {
          "version": 5,
          "nodeIds": [1],
          "edges": [],
          "npcs": [
            {
              "entityId": 1, "extraversion": 0, "neuroticism": 0,
              "emotions": [0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0],
              "lastUpdateTime": 0, "attitudes": [], "praises": []
            }
          ],
          "actions": []
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("эмоций", ex.Message);
        Assert.Contains("10", ex.Message);
    }

    [Fact]
    public void Deserialize_V9With10Emotions_Rejected()
    {
        // §10.4: версии 6+ — ровно 24 эмоции.
        const string json = """
        {
          "version": 9,
          "nodeIds": [1],
          "edges": [],
          "npcs": [
            {
              "entityId": 1, "extraversion": 0, "neuroticism": 0,
              "emotions": [0,0,0,0,0,0,0,0,0,0],
              "lastUpdateTime": 0, "attitudes": [], "praises": []
            }
          ],
          "actions": []
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("эмоций", ex.Message);
    }

    [Fact]
    public void Deserialize_EmotionCausesInV7_RejectedAsVersionGateViolation()
    {
        // §10.8: данные, присутствующие вопреки version gate, не исчезают молча — файл отклоняется.
        const string json = """
        {
          "version": 7,
          "nodeIds": [1],
          "edges": [],
          "npcs": [
            {
              "entityId": 1, "extraversion": 0, "neuroticism": 0,
              "emotions": [0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0],
              "lastUpdateTime": 0, "attitudes": [], "praises": [],
              "emotionCauses": [null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null]
            }
          ],
          "actions": []
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("emotionCauses", ex.Message);
    }

    [Fact]
    public void Deserialize_RumorsInV1_RejectedAsVersionGateViolation()
    {
        const string json = """
        {
          "version": 1,
          "nodeIds": [1, 2],
          "edges": [],
          "npcs": [],
          "actions": [],
          "rumors": [
            {
              "ownerId": 2, "fromId": 1, "toId": 2,
              "relationship": { "type": "SocialRelation", "liking": 0.5, "dominance": 0, "familiarity": 0, "solidarity": 0 },
              "certainty": 0.8, "sourceId": 1, "time": 0
            }
          ]
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("rumors", ex.Message);
        Assert.Contains("версии 2", ex.Message);
    }

    [Fact]
    public void Deserialize_OccurredEventWithZeroCertainty_Rejected()
    {
        // §10.6: Occurred требует certainty > 0.
        const string json = """
        {
          "version": 9,
          "nodeIds": [1],
          "edges": [],
          "npcs": [],
          "actions": [],
          "events": [
            { "perceiverId": 1, "agentId": 1, "actionId": 1, "patientId": 1, "dc": 1, "time": 0, "status": 0, "certainty": 0, "kind": 0 }
          ]
        }
        """;

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
        Assert.Contains("Occurred", ex.Message);
    }

    [Fact]
    public void Restore_NaNEmotion_Rejected()
    {
        // §10.5: NaN не восстанавливается и не клампится молча. Через JSON такое значение
        // не прочитать (System.Text.Json отклоняет NaN-литералы), поэтому снапшот строится
        // в коде — Restore валидирует независимо от Deserialize.
        var emotions = Enumerable.Repeat(0f, EmotionVector.Count).ToArray();
        emotions[(int)EmotionKind.Joy] = float.NaN;
        var snapshot = new SimulationSnapshot(
            9,
            new[] { 1 },
            Array.Empty<EdgeSnapshot>(),
            new[]
            {
                new NpcSnapshot(1, 0f, 0f, emotions, 0f,
                    Array.Empty<AttitudeSnapshot>(), Array.Empty<PraiseSnapshot>(), null),
            },
            Array.Empty<ActionSnapshot>(),
            null);

        Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
    }

    [Fact]
    public void Deserialize_OutOfRangeSocialRelation_RejectedNotClamped()
    {
        // §10.5: повреждённый файл (liking вне [-1,1]) не молча клампится конструктором —
        // чтение отклоняется с явной ошибкой на границе файла (SocialRelationSerializer).
        const string json = """
        {
          "version": 9,
          "nodeIds": [1, 2],
          "edges": [
            {
              "ownerId": 1, "fromId": 1, "toId": 2, "isHistory": false,
              "relationships": [ { "type": "SocialRelation", "liking": 5, "dominance": 0, "familiarity": 0, "solidarity": 0 } ]
            }
          ],
          "npcs": [],
          "actions": []
        }
        """;

        Assert.Throws<InvalidDataException>(() => SnapshotJson.Deserialize(json));
    }

    [Fact]
    public void Restore_MaxHistoryLessThanHistoryLength_Rejected()
    {
        var snapshot = new SimulationSnapshot(
            9,
            new[] { 1, 2 },
            new[]
            {
                new EdgeSnapshot(1, 1, 2, true,
                    new IRelationship[]
                    {
                        new SocialRelation(0.5f, 0f, 0f, 0f),
                        new SocialRelation(0.6f, 0f, 0f, 0f),
                        new SocialRelation(0.7f, 0f, 0f, 0f),
                    },
                    Initial: new SocialRelation(0.5f, 0f, 0f, 0f),
                    MaxHistory: 2),
            },
            Array.Empty<NpcSnapshot>(),
            Array.Empty<ActionSnapshot>(),
            null);

        Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
    }
}
