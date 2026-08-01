using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Замкнутость петли attitude: attitude к NPC должен выводиться из Liking ребра,
/// а изменение Liking должно влиять на оценку следующих событий (статья Ochs, III-A-2).
/// </summary>
public class AttitudeFeedbackLoopTests
{
    private static SocialDynamicsEngine CreateEngine(out DeepGraph graph, out ActionDictionary actions)
    {
        graph = new DeepGraph();
        actions = new ActionDictionary();
        return new SocialDynamicsEngine(graph, actions);
    }

    [Fact]
    public void Attitude_TowardNpc_FollowsLikingOnEdge()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(new ActionId(1), 0.6f);

        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        engine.SetInitialRelation(1, 2, new SocialRelation(0.8f, 0f, 0f, 0f));

        engine.Perceive(1, new GameEvent(agentId: 2, action: new ActionId(1), patientId: 2, dc: 1f), time: 0f);

        // attitude(1→2) = 0.8, effect = 0.6 → joy с интенсивностью average(0.8, 0.6) = 0.7.
        Assert.Equal(0.7f, engine.GetState(1).Emotions[EmotionKind.Joy], precision: 5);
    }

    [Fact]
    public void Attitude_TowardNpc_ChangesAfterRelationUpdate()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(new ActionId(1), -0.8f);

        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, new SocialRelation(0.5f, 0f, 0f, 0f), SocialRelation.Neutral);

        // Первое событие: attitude(1→2) = 0.5 → distress, обновляет liking вниз.
        engine.Perceive(1, new GameEvent(agentId: 2, action: new ActionId(1), patientId: 2, dc: 1f), time: 0f);
        float firstIntensity = engine.GetState(1).Emotions[EmotionKind.Distress];

        // Второе такое же событие: attitude уже ниже, интенсивность должна измениться.
        engine.Perceive(1, new GameEvent(agentId: 2, action: new ActionId(1), patientId: 2, dc: 1f), time: 1f);
        float secondIntensity = engine.GetState(1).Emotions[EmotionKind.Distress];

        Assert.NotEqual(firstIntensity, secondIntensity);
    }

    [Fact]
    public void Attitude_TowardSelf_StillComesFromAppraisal()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(new ActionId(1), 0.6f);

        var npc = engine.RegisterNpc(1);
        graph.AddNode(new Node(1));
        npc.Appraisal.SetAttitude(1, 0.9f);

        engine.Perceive(1, new GameEvent(agentId: 1, action: new ActionId(1), patientId: 1, dc: 1f), time: 0f);

        // attitude(self) = 0.9, effect = 0.6 → joy = 0.75.
        Assert.Equal(0.75f, engine.GetState(1).Emotions[EmotionKind.Joy], precision: 5);
    }

    [Fact]
    public void Attitude_TowardNonNpcEntity_StillComesFromAppraisal()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(new ActionId(1), -0.6f);

        var npc = engine.RegisterNpc(1);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(100)); // не-NPC
        npc.Appraisal.SetAttitude(100, 0.7f);

        engine.Perceive(1, new GameEvent(agentId: 1, action: new ActionId(1), patientId: 100, dc: 1f), time: 0f);

        // attitude(1→100) = 0.7, effect = -0.6 → distress = average(0.7, 0.6) = 0.65.
        Assert.Equal(0.65f, engine.GetState(1).Emotions[EmotionKind.Distress], precision: 5);
    }
}
