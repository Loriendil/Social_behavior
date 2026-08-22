using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

public class ActionKnowledgeRumorTests
{
    private static readonly ActionId Hit = new(1);
    private static readonly RumorParameters Parameters = new() { HopDecay = 0.8f, TrustFloor = 0.1f };

    [Fact]
    public void PerceiveRumor_ActionKnowledge_ProducesEmotionAndRelation()
    {
        // Стенд из задания: 5 персонажей, у NPC 5 attitude(5→2) = 0.85,
        // действие 1 с effect = -1; слух от 4: «1 совершил действие 1 над 2», certainty 0.8.
        var (engine, graph) = CreateStand();
        const float certainty = 0.8f;
        var rumor = new KnowledgeItem(
            fromId: 1,
            toId: 2,
            new ActionKnowledge(agentId: 1, actionId: Hit.Value, patientId: 2),
            certainty: certainty,
            sourceId: 4,
            time: 0f);

        engine.PerceiveRumor(5, rumor, time: 0f, Parameters);

        // Эмоции совпадают (эпсилон 1e-4) с прямым Perceive того же события: Occurred с
        // certainty слуха — знание о совершённом действии, а не об ожидаемом (R4-C4).
        var (directEngine, _) = CreateStand();
        directEngine.Perceive(5, new GameEvent(1, Hit, 2, EventStatus.Occurred, certainty), time: 0f);
        foreach (EmotionKind kind in Enum.GetValues<EmotionKind>())
        {
            Assert.Equal(
                directEngine.GetState(5).Emotions[kind],
                engine.GetState(5).Emotions[kind],
                precision: 4);
        }
        // Sanity: ветка effect<0 / attitude>0 при Occurred даёт Distress > 0 (не Fear).
        Assert.True(engine.GetState(5).Emotions[EmotionKind.Distress] > 0f);

        // Ребро 5→1 (SocialRelation) создано конвейером Perceive, liking сместился в минус
        // (Distress входит в LikingNegative по рис. 4 статьи Ochs).
        var edge = graph.GetEdge<SocialRelation>(graph.GetNode(5)!, graph.GetNode(1)!);
        Assert.NotNull(edge);
        Assert.True(((SocialRelation)edge.Relationship).Liking < 0f);

        // Слух принят и сохранён для ретрансляции.
        Assert.Single(engine.RumorsOf(5));
    }

    [Fact]
    public void PerceiveRumor_AboutCompletedAction_ProducesDistressNotFear()
    {
        // Слух о СОВЕРШЁННОМ действии — это не ожидание будущего: даже при certainty < 1
        // эмоция — distress (огорчение свершившимся фактом), а не fear/hope (R4-C4).
        var (engine, _) = CreateStand();
        var rumor = new KnowledgeItem(
            fromId: 1,
            toId: 2,
            new ActionKnowledge(agentId: 1, actionId: Hit.Value, patientId: 2),
            certainty: 0.6f,
            sourceId: 4,
            time: 0f);

        engine.PerceiveRumor(5, rumor, time: 0f, Parameters);

        var emotions = engine.GetState(5).Emotions;
        Assert.True(emotions[EmotionKind.Distress] > 0f);
        Assert.Equal(0f, emotions[EmotionKind.Fear], precision: 5);
        Assert.Equal(0f, emotions[EmotionKind.Hope], precision: 5);
    }

    [Fact]
    public void PerceiveRumor_LowerCertainty_ProducesWeakerEmotion()
    {
        // Certainty масштабирует интенсивность distress: тот же слух с certainty 0.4
        // даёт ровно 0.4 от интенсивности при certainty 1.0.
        var (engineCertain, _) = CreateStand();
        var (engineUncertain, _) = CreateStand();

        engineCertain.PerceiveRumor(5, BuildRumor(certainty: 1.0f), time: 0f, Parameters);
        engineUncertain.PerceiveRumor(5, BuildRumor(certainty: 0.4f), time: 0f, Parameters);

        float certain = engineCertain.GetState(5).Emotions[EmotionKind.Distress];
        float uncertain = engineUncertain.GetState(5).Emotions[EmotionKind.Distress];
        Assert.True(certain > 0f);
        Assert.Equal(certain * 0.4f, uncertain, precision: 4);
    }

    private static KnowledgeItem BuildRumor(float certainty) =>
        new(
            fromId: 1,
            toId: 2,
            new ActionKnowledge(agentId: 1, actionId: Hit.Value, patientId: 2),
            certainty: certainty,
            sourceId: 4,
            time: 0f);

    [Fact]
    public void PerceiveRumor_ZeroCertainty_NotAcceptedAndNoEmotion()
    {
        // Явная защита: слух с нулевой уверенностью не принимается и не доходит до ToEvent
        // (Occurred-событие с certainty = 0 запрещено конструктором GameEvent).
        var (engine, _) = CreateStand();

        Assert.False(engine.PerceiveRumor(5, BuildRumor(certainty: 0f), time: 0f, Parameters));
        Assert.Empty(engine.RumorsOf(5));
        Assert.Equal(0f, engine.GetState(5).Emotions[EmotionKind.Distress], precision: 5);
    }

    [Fact]
    public void PerceiveRumor_ActionKnowledge_MoreCertainSecondReport_IsAccepted()
    {
        var (engine, graph) = CreateStand();

        var weak = new KnowledgeItem(
            fromId: 1,
            toId: 2,
            new ActionKnowledge(agentId: 1, actionId: Hit.Value, patientId: 2),
            certainty: 0.5f,
            sourceId: 4,
            time: 0f);
        Assert.True(engine.PerceiveRumor(5, weak, time: 0f, Parameters));

        var strong = new KnowledgeItem(
            fromId: 1,
            toId: 2,
            new ActionKnowledge(agentId: 1, actionId: Hit.Value, patientId: 2),
            certainty: 1.0f,
            sourceId: 4,
            time: 1f);
        Assert.True(engine.PerceiveRumor(5, strong, time: 1f, Parameters));

        // Сохранён последний (более сильный) слух.
        var stored = Assert.Single(engine.RumorsOf(5));
        Assert.Equal(1.0f, stored.Certainty, precision: 5);
    }

    [Fact]
    public void PerceiveRumor_ActionKnowledge_LessCertainSecondReport_IsRejected()
    {
        var (engine, graph) = CreateStand();

        var strong = new KnowledgeItem(
            fromId: 1,
            toId: 2,
            new ActionKnowledge(agentId: 1, actionId: Hit.Value, patientId: 2),
            certainty: 1.0f,
            sourceId: 4,
            time: 0f);
        Assert.True(engine.PerceiveRumor(5, strong, time: 0f, Parameters));

        var emotionsAfterAccepted = engine.GetState(5).Emotions;
        var edgeAfterAccepted = (SocialRelation)graph
            .GetEdge<SocialRelation>(graph.GetNode(5)!, graph.GetNode(1)!)!.Relationship;

        var weak = new KnowledgeItem(
            fromId: 1,
            toId: 2,
            new ActionKnowledge(agentId: 1, actionId: Hit.Value, patientId: 2),
            certainty: 0.5f,
            sourceId: 4,
            time: 1f);
        Assert.False(engine.PerceiveRumor(5, weak, time: 1f, Parameters));

        foreach (EmotionKind kind in Enum.GetValues<EmotionKind>())
        {
            Assert.Equal(emotionsAfterAccepted[kind], engine.GetState(5).Emotions[kind], precision: 5);
        }
        var edgeNow = (SocialRelation)graph
            .GetEdge<SocialRelation>(graph.GetNode(5)!, graph.GetNode(1)!)!.Relationship;
        Assert.Equal(edgeAfterAccepted.Liking, edgeNow.Liking, precision: 5);
        Assert.Single(engine.RumorsOf(5));
    }

    [Fact]
    public void PerceiveRumor_ActionKnowledge_SameFactFromMoreTrustedSource_IsAccepted()
    {
        var (engine, graph) = CreateStand();

        // Первый слух от ненадёжного источника 4 (нейтральное отношение 5→4).
        var fromNeutral = new KnowledgeItem(
            fromId: 1,
            toId: 2,
            new ActionKnowledge(agentId: 1, actionId: Hit.Value, patientId: 2),
            certainty: 1.0f,
            sourceId: 4,
            time: 0f);
        Assert.True(engine.PerceiveRumor(5, fromNeutral, time: 0f, Parameters));

        // Второй слух о том же факте от друга 3 (положительное отношение 5→3).
        engine.SetInitialRelation(5, 3, new SocialRelation(liking: 0.9f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        var fromFriend = new KnowledgeItem(
            fromId: 1,
            toId: 2,
            new ActionKnowledge(agentId: 1, actionId: Hit.Value, patientId: 2),
            certainty: 1.0f,
            sourceId: 3,
            time: 1f);
        Assert.True(engine.PerceiveRumor(5, fromFriend, time: 1f, Parameters));

        var stored = Assert.Single(engine.RumorsOf(5));
        Assert.Equal(3, stored.SourceId);
    }

    private static (SocialDynamicsEngine Engine, DeepGraph Graph) CreateStand()
    {
        var graph = new DeepGraph();
        for (int id = 1; id <= 5; id++)
        {
            graph.AddNode(new Node(id));
        }

        var actions = new ActionDictionary();
        actions.SetEffect(Hit, -1f);
        var engine = new SocialDynamicsEngine(graph, actions);
        for (int id = 1; id <= 5; id++)
        {
            engine.RegisterNpc(id);
        }
        engine.SetInitialRelation(5, 2, new SocialRelation(liking: 0.85f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        // Отношение 5→4 нужно, чтобы доверие к источнику слухов было ненулевым.
        engine.SetInitialRelation(5, 4, new SocialRelation(liking: 0.2f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        return (engine, graph);
    }
}
