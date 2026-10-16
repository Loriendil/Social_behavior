using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;
using RelationshipCore.Tests.Dynamics;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Граница шага взаимодействия (ADR-015): суммарная дельта применяется один раз на отношение;
/// прямые вызовы вне шага — немедленное применение (совместимость API).
/// </summary>
public class InteractionStepTests
{
    private static readonly ActionId Harm = new(1);

    private static (SocialDynamicsEngine Engine, DeepGraph Graph, NpcState Perceiver) CreateEngine(int npcCount)
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Harm, -0.8f);
        var engine = new SocialDynamicsEngine(graph, actions);
        for (int id = 1; id <= npcCount; id++)
        {
            engine.RegisterNpc(id);
            graph.AddNode(new Node(id));
            // Attitude к себе 0.9: distress = avg(0.9, 0.8) × certainty = 0.85 × certainty.
            engine.GetState(id).Appraisal.SetAttitude(id, 0.9f);
        }

        return (engine, graph, engine.GetState(1));
    }

    private static SocialRelation Relation(DeepGraph graph) =>
        (SocialRelation)graph.GetEdge<SocialRelation>(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;

    [Fact]
    public void InteractionStep_SummedDeltaAppliedOnce_OrderIndependent()
    {
        // Два события одного момента по одному отношению (certainty 1 и 0.5): демпфер берётся
        // от суммарной дельты, а не от каждой по отдельности — порядок событий не влияет.
        var (engineA, graphA, _) = CreateEngine(2);
        var (engineB, graphB, _) = CreateEngine(2);
        SeedHistoryEdge(graphA);
        SeedHistoryEdge(graphB);

        engineA.BeginInteractionStep();
        engineA.Perceive(1, new GameEvent(2, Harm, 1, EventStatus.Occurred, 1f), time: 0f);
        engineA.Perceive(1, new GameEvent(2, Harm, 1, EventStatus.Occurred, 0.5f), time: 0f);
        engineA.EndInteractionStep();

        engineB.BeginInteractionStep();
        engineB.Perceive(1, new GameEvent(2, Harm, 1, EventStatus.Occurred, 0.5f), time: 0f);
        engineB.Perceive(1, new GameEvent(2, Harm, 1, EventStatus.Occurred, 1f), time: 0f);
        engineB.EndInteractionStep();

        Assert.Equal(Relation(graphA), Relation(graphB));
        // Суммарная дельта = −(0.85 + 0.425) = −1.275; gain 0.3, демпфер при current=0 равен 1.
        FloatAssert.Approximately(-0.3825f, Relation(graphA).Dominance);
        FloatAssert.Approximately(-0.3825f, Relation(graphA).Liking);
        // Одно применение на отношение: начальное + одна запись (прямые вызовы дали бы две).
        Assert.Equal(2, ((HistoryEdge)graphA.GetEdge<SocialRelation>(graphA.GetNode(1)!, graphA.GetNode(2)!)!).Count);
    }

    private static void SeedHistoryEdge(DeepGraph graph) =>
        graph.AddDirectEdge(new HistoryEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral));

    [Fact]
    public void DirectCalls_OutsideStep_ApplyImmediately()
    {
        // Совместимость API (ADR-015): прямой вызов Perceive вне границы — шаг из одного
        // события с немедленным применением, как прежде.
        var (engine, graph, _) = CreateEngine(2);
        SeedHistoryEdge(graph);

        engine.Perceive(1, new GameEvent(2, Harm, 1, EventStatus.Occurred, 1f), time: 0f);

        Assert.True(Relation(graph).Dominance < 0f); // применено сразу, без EndInteractionStep
        engine.Perceive(1, new GameEvent(2, Harm, 1, EventStatus.Occurred, 0.5f), time: 0f);
        Assert.Equal(3, ((HistoryEdge)graph.GetEdge<SocialRelation>(graph.GetNode(1)!, graph.GetNode(2)!)!).Count);
    }

    [Fact]
    public void InteractionStepBoundary_NestedBeginAndEndWithoutBegin_Throw()
    {
        var (engine, _, _) = CreateEngine(2);

        Assert.Throws<InvalidOperationException>(() => engine.EndInteractionStep());
        engine.BeginInteractionStep();
        Assert.Throws<InvalidOperationException>(() => engine.BeginInteractionStep());
        engine.EndInteractionStep();
    }

    [Fact]
    public void InteractionStep_CauseFromStrongestEventOfSameType()
    {
        // Стыковка с ADR-016: несколько событий одного типа в одном шаге — причина у события
        // с наибольшим значением по этому типу, независимо от порядка.
        var (engineA, _, _) = CreateEngine(3);
        var (engineB, _, _) = CreateEngine(3);

        engineA.BeginInteractionStep();
        engineA.Perceive(1, new GameEvent(2, Harm, 1, EventStatus.Occurred, 0.5f), time: 0f); // 0.425
        engineA.Perceive(1, new GameEvent(3, Harm, 1, EventStatus.Occurred, 1f), time: 0f);  // 0.85
        engineA.EndInteractionStep();

        engineB.BeginInteractionStep();
        engineB.Perceive(1, new GameEvent(3, Harm, 1, EventStatus.Occurred, 1f), time: 0f);
        engineB.Perceive(1, new GameEvent(2, Harm, 1, EventStatus.Occurred, 0.5f), time: 0f);
        engineB.EndInteractionStep();

        Assert.Equal(3, engineA.GetState(1).CauseOf(EmotionKind.Distress));
        Assert.Equal(3, engineB.GetState(1).CauseOf(EmotionKind.Distress));
    }
}
