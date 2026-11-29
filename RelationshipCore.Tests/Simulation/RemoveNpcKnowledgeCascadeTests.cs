using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Каскадное удаление знаний об удалённом NPC (§11 TASK_implementation_state_integrity_rev1.md):
/// записи других владельцев, где удалённый участвует как FromId/ToId, удаляются вместе
/// с рёбрами; знания только об оставшихся NPC не затрагиваются; relay удалённого невозможен.
/// </summary>
public class RemoveNpcKnowledgeCascadeTests
{
    /// <summary>
    /// Стенд: NPC 1 (удаляемый агент), 2 (пациент), 3 и 4 (наблюдатели). 3 — очевидец
    /// события «1 ударил 2» и пересказал его 4; у 3 есть также знание об оставшихся
    /// («4 совершил действие 2 над 2»).
    /// </summary>
    private static (SocialDynamicsEngine Engine, DeepGraph Graph) CreateStand()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(new ActionId(1), -0.8f);
        actions.SetEffect(new ActionId(2), -0.6f);
        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { 1, 2, 3, 4 })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        engine.Perceive(3, GameEvent.Occurred(agentId: 1, new ActionId(1), patientId: 2), time: 0f);
        Assert.True(engine.RelayRumor(3, 4, fromId: 1, toId: 2, typeof(ActionKnowledge), time: 1f));

        // Знание 3 только об оставшихся NPC: не должно пострадать.
        engine.Perceive(3, GameEvent.Occurred(agentId: 4, new ActionId(2), patientId: 2), time: 2f);

        return (engine, graph);
    }

    [Fact]
    public void RemoveNpc_PurgesOthersKnowledgeAboutRemovedNpc()
    {
        var (engine, graph) = CreateStand();

        Assert.True(engine.RemoveNpc(1));

        // У обоих наблюдателей знание об удалённом исчезло; знание об оставшихся — на месте.
        var rumorsOf3 = engine.RumorsOf(3);
        Assert.Single(rumorsOf3);
        Assert.Equal(2, ((ActionKnowledge)rumorsOf3[0].Relationship).ActionValue);
        Assert.Empty(engine.RumorsOf(4));

        // Граф согласован с хранилищем: рёбер с участием удалённого ни у кого нет.
        foreach (var owner in graph.Nodes)
        {
            Assert.DoesNotContain(graph.GetEdges(owner),
                e => e.From.EntityId == 1 || e.To.EntityId == 1);
        }

        // Relay знания об удалённом невозможен: его больше нет ни у кого.
        var gone = new KnowledgeItem(1, 2, new ActionKnowledge(1, 1, 2), certainty: 1f, sourceId: 3, time: 3f);
        Assert.False(engine.RelayRumor(3, 4, gone, time: 3f));

        // Знание об оставшихся по-прежнему передаётся.
        Assert.True(engine.RelayRumor(3, 4, fromId: 4, toId: 2, typeof(ActionKnowledge), time: 3f));
    }

    [Fact]
    public void RemoveNpc_ClearsOthersAppraisalAndEmotionCauses()
    {
        // C6 аудита: после удаления сущности attitude к ней и причины эмоций у оставшихся
        // NPC вычищаются — иначе удалённые оценки продолжали бы работать и воскресали.
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(new ActionId(1), -0.8f);
        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { 1, 3, 4 })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        engine.GetState(3).Appraisal.SetAttitude(1, 0.9f);
        engine.GetState(3).Appraisal.SetAttitude(3, 0.8f);
        engine.GetState(4).Appraisal.SetAttitude(2, 0.5f);
        engine.Perceive(3, GameEvent.Occurred(agentId: 1, new ActionId(1), patientId: 3), time: 0f);
        Assert.Equal(1, engine.GetState(3).CauseOf(EmotionKind.Distress));

        Assert.True(engine.RemoveNpc(1));

        Assert.Equal(0f, engine.GetState(3).Appraisal.GetAttitude(1));
        Assert.Null(engine.GetState(3).CauseOf(EmotionKind.Distress));
        // Запись к ДРУГОМУ персонажу (2) не затронута.
        Assert.Equal(0.5f, engine.GetState(4).Appraisal.GetAttitude(2), precision: 5);
    }

    [Fact]
    public void RemoveNpc_ReverseDirectionRelationKnowledge_AlsoPurged()
    {
        // Удаляемый участвует как ToId (пациент): знание «4 совершил действие 2 над 1».
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { 1, 3, 4 })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        engine.Perceive(3, GameEvent.Occurred(agentId: 4, new ActionId(2), patientId: 1), time: 0f);
        Assert.Single(engine.RumorsOf(3));

        Assert.True(engine.RemoveNpc(1));

        Assert.Empty(engine.RumorsOf(3));
        Assert.DoesNotContain(graph.GetEdges(graph.GetNode(3)!),
            e => e.From.EntityId == 1 || e.To.EntityId == 1);
    }
}
