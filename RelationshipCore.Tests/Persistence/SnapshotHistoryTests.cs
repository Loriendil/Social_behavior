using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Persistence;

/// <summary>
/// Снапшот истории отношений (TASK_history_core.md, §5 «Снапшот»): round-trip с историей,
/// чтение старых файлов с isHistory=false, страж версии формата.
/// </summary>
public class SnapshotHistoryTests
{
    private const int Alice = 1;
    private const int Bob = 2;

    private static readonly ActionId Help = new(1);

    private static readonly SocialRelation Initial =
        new(liking: 0.5f, dominance: 0f, familiarity: 0.2f, solidarity: 0f);

    [Fact]
    public void RoundTrip_PreservesFullHistoryAndInitialRelation()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Help, 0.6f);
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(Alice);
        engine.RegisterNpc(Bob);
        graph.AddNode(new Node(Alice));
        graph.AddNode(new Node(Bob));

        engine.SetInitialRelation(Alice, Bob, Initial);
        for (int i = 0; i < 4; i++)
        {
            engine.Perceive(Alice, new GameEvent(Bob, Help, Alice, dc: 0.8f), time: i);
        }

        var before = (HistoryEdge)graph.GetEdge<SocialRelation>(graph.GetNode(Alice)!, graph.GetNode(Bob)!)!;
        Assert.Equal(5, before.Count);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(engine))));

        var after = restored.Graph.GetEdge<SocialRelation>(
            restored.Graph.GetNode(Alice)!, restored.Graph.GetNode(Bob)!);
        var afterHistory = Assert.IsType<HistoryEdge>(after); // isHistory == true
        Assert.Equal(5, afterHistory.Count);
        for (int i = 0; i < before.Count; i++)
        {
            Assert.True(before.History[i].Matches(afterHistory.History[i]),
                $"Запись {i} не совпала после round-trip.");
        }

        Assert.True(restored.Engine.GetInitialRelation(Alice, Bob)!.Matches(Initial));
        Assert.True(restored.Engine.GetCurrentRelation(Alice, Bob)!.Matches(before.Relationship));
    }

    [Fact]
    public void LegacySnapshot_WithIsHistoryFalse_StillRestores()
    {
        // Существующая фикстура формата: isHistory=false, единственный элемент в relationships.
        const string json = """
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
          "npcs": [],
          "actions": []
        }
        """;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json));

        var edge = restored.Graph.GetEdge<SocialRelation>(
            restored.Graph.GetNode(Alice)!, restored.Graph.GetNode(Bob)!);
        Assert.NotNull(edge);
        Assert.Equal(0.5f, ((SocialRelation)edge!.Relationship).Liking);

        // Ограничение ADR-011 снято (TASK_edge_lifecycle_core_rev4.md): isHistory: false —
        // признак файла, сохранённого до включения истории; ребро SocialRelation всё равно
        // восстанавливается как HistoryEdge, значение из файла — нулевая позиция истории.
        var historyEdge = Assert.IsType<HistoryEdge>(edge);
        Assert.Equal(1, historyEdge.Count);
        Assert.Equal(0.5f, restored.Engine.GetInitialRelation(Alice, Bob)!.Liking);
        Assert.Equal(0.5f, restored.Engine.GetCurrentRelation(Alice, Bob)!.Liking);
    }

    [Fact]
    public void LegacySnapshot_RestoredEdge_AccumulatesHistoryFromFileValue()
    {
        // Главная проверка Д2 (TASK_edge_lifecycle_core_rev4.md): до правки восстановленное
        // из isHistory: false ребро историю не накапливало вовсе — обновление уходило
        // в сеттер обычного Edge, а GetInitialRelation возвращал текущее значение.
        const string json = """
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
          "npcs": [],
          "actions": []
        }
        """;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json));
        restored.Engine.RegisterNpc(Alice);
        restored.Engine.RegisterNpc(Bob);

        // Обновление отношения 1 -> 2 передачей информации (listener=1, speaker=2).
        restored.Engine.TransferInformation(speakerId: Bob, listenerId: Alice, confidentiality: 0.5f, time: 0f);

        var edge = Assert.IsType<HistoryEdge>(restored.Graph.GetEdge<SocialRelation>(
            restored.Graph.GetNode(Alice)!, restored.Graph.GetNode(Bob)!));
        Assert.Equal(2, edge.Count);

        var initial = restored.Engine.GetInitialRelation(Alice, Bob);
        var current = restored.Engine.GetCurrentRelation(Alice, Bob);
        Assert.Equal(0.5f, initial!.Liking); // начальное — значение из файла
        Assert.Equal(0f, initial.Familiarity);
        Assert.Equal(0.5f, current!.Liking);
        Assert.True(current.Familiarity > 0f); // текущее — после обновления
    }

    [Fact]
    public void LegacySnapshot_KnowledgeEdge_StaysPlainEdge()
    {
        // История предусмотрена только для SocialRelation (ADR-011); рёбра знания
        // восстанавливаются обычными Edge независимо от снятого ограничения.
        const string json = """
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
                { "type": "ActionKnowledge", "agentId": 1, "actionId": 1, "patientId": 2 }
              ]
            }
          ],
          "npcs": [],
          "actions": []
        }
        """;

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(json));

        var edge = restored.Graph.GetNodeEdge<ActionKnowledge>(
            restored.Graph.GetNode(Alice)!, restored.Graph.GetNode(Alice)!, restored.Graph.GetNode(Bob)!);
        Assert.IsType<Edge>(edge); // именно Edge, не HistoryEdge
    }

    [Fact]
    public void CurrentVersion_Is14()
    {
        // Страж против самовольного поднятия версии формата снапшота (TASK_history_core.md, §2.2).
        // Поднята до 8 намеренно: покомпонентная причина эмоции (ADR-016,
        // TASK_wave1_perception_pipeline_rev1.md, Ш3). Поднята до 9 намеренно: неизменное
        // начальное значение и граница окна истории ребра (§9
        // TASK_implementation_state_integrity_rev1.md). Поднята до 10 намеренно:
        // версионные ворота шага ObjectPerception — новых секций нет (этап B, ADR-018,
        // TASK_stageB_core_attraction_rev1.md). Поднята до 11 намеренно: maxRumorsPerNpc
        // и expressionFilter NPC (TASK_cleanup_pre_stageC_rev1.md, §2.3). Поднята до 12
        // намеренно: merits NPC и контекстные переопределения шага события (этап C,
        // ADR-019, TASK_GLM_stageC_fortunes_rev1.md). Поднята до 13 намеренно: сериализатор
        // MembershipBelief и миграция косвенных MemberRelationship (подэтап S1, ADR-020,
        // TASK_GLM_oconnor_synergy_s1.md). Поднята до 14 намеренно: roles NPC, секция
        // roleExpectations и activeAgentRole шага (подэтап S2, ADR-021,
        // TASK_GLM_role_incongruity_s2.md).
        Assert.Equal(14, SnapshotMapper.CurrentVersion);
    }
}
