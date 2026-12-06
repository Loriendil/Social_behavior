using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Groups;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// MembershipBelief + KnowMembership + CommitKnowledge (подэтап S1, ADR-020): контракт
/// слота true/false, первичное и внешнее знание, вытеснение без «висящих» рёбер,
/// ретрансляция обоих значений, объективное членство не трогается, отсутствие
/// субъективного всеведения.
/// </summary>
public class MembershipBeliefTests
{
    private const int Knower = 1, Subject = 2, Group = 3, Source = 4;

    private static (SocialDynamicsEngine Engine, DeepGraph Graph) CreateStand()
    {
        var graph = new DeepGraph();
        var engine = new SocialDynamicsEngine(graph, new ActionDictionary());
        foreach (var id in new[] { Knower, Subject, Group, Source })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        return (engine, graph);
    }

    [Fact]
    public void KnowMembership_Primary_CreatesBelievedMember()
    {
        var (engine, graph) = CreateStand();

        Assert.True(engine.KnowMembership(Knower, Subject, Group, isMember: true, 1f, Knower, 0f));

        var owner = graph.GetNode(Knower)!;
        var edge = graph.GetNodeEdge(owner, graph.GetNode(Subject)!, graph.GetNode(Group)!, typeof(MembershipBelief));
        Assert.NotNull(edge);
        Assert.True(((MembershipBelief)edge!.Relationship).IsMember);
        var item = Assert.Single(engine.RumorsOf(Knower));
        Assert.Equal(1f, item.Certainty);
        Assert.Equal(Knower, item.SourceId);
    }

    [Fact]
    public void KnowMembership_TrueAndFalse_ShareOneSlot()
    {
        // true и false делят один upsert-слот (MembershipBelief без IKnowledgeIdentity):
        // после разоблачения — одно ребро и одна запись, обе со значением false.
        var (engine, graph) = CreateStand();
        Assert.True(engine.KnowMembership(Knower, Subject, Group, true, 1f, Knower, 0f));
        Assert.True(engine.KnowMembership(Knower, Subject, Group, false, 1f, Knower, 1f));

        var owner = graph.GetNode(Knower)!;
        var edges = graph.GetEdges(owner, graph.GetNode(Subject)!, graph.GetNode(Group)!)
            .Where(e => e.Relationship is MembershipBelief)
            .ToList();
        var edge = Assert.Single(edges);
        Assert.False(((MembershipBelief)edge.Relationship).IsMember);
        var item = Assert.Single(engine.RumorsOf(Knower));
        Assert.False(((MembershipBelief)item.Relationship).IsMember);
    }

    [Fact]
    public void KnowMembership_Primary_ReplacesAtEqualOrLowerCertainty()
    {
        // Первичное знание заменяет тот же ключ даже при равной или МЕНЬШЕЙ certainty
        // (по образцу RecordFirsthandKnowledge) — регрессионный сценарий §9.2.2.
        var (engine, _) = CreateStand();
        Assert.True(engine.KnowMembership(Knower, Subject, Group, true, 1f, Knower, 0f));

        // Равная certainty, инвертированное значение — принимается.
        Assert.True(engine.KnowMembership(Knower, Subject, Group, false, 1f, Knower, 1f));
        Assert.False(((MembershipBelief)Assert.Single(engine.RumorsOf(Knower)).Relationship).IsMember);

        // Меньшая certainty, прямое обновление — тоже принимается.
        Assert.True(engine.KnowMembership(Knower, Subject, Group, true, 0.5f, Knower, 2f));
        var item = Assert.Single(engine.RumorsOf(Knower));
        Assert.True(((MembershipBelief)item.Relationship).IsMember);
        Assert.Equal(0.5f, item.Certainty, precision: 5);
    }

    [Fact]
    public void KnowMembership_External_EqualWeightRejected_StrongerAccepted()
    {
        // Внешнее сообщение идёт правилу доверия: равное по силе отклоняется,
        // строго бо́льшее принимается.
        var (engine, _) = CreateStand();
        // Внешний источник нейтрален (trust = 0.3 при нейтральном отношении).
        Assert.True(engine.KnowMembership(Knower, Subject, Group, true, 0.6f, Source, 0f));

        // Равная сила (тот же источник, та же certainty) → отклонено.
        Assert.False(engine.KnowMembership(Knower, Subject, Group, false, 0.6f, Source, 1f));
        Assert.True(((MembershipBelief)Assert.Single(engine.RumorsOf(Knower)).Relationship).IsMember);

        // Строго бо́льшая сила (certainty 1.0 > 0.6) → принято.
        Assert.True(engine.KnowMembership(Knower, Subject, Group, false, 1f, Source, 2f));
        Assert.False(((MembershipBelief)Assert.Single(engine.RumorsOf(Knower)).Relationship).IsMember);
    }

    [Fact]
    public void KnowMembership_Validation_SymmetricToReceiveRumor()
    {
        var (engine, _) = CreateStand();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => engine.KnowMembership(GameEvent.NoAgent, Subject, Group, true, 1f, Knower, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => engine.KnowMembership(Knower, GameEvent.UnknownAgent, Group, true, 1f, Knower, 0f));
        Assert.Throws<InvalidOperationException>(
            () => engine.KnowMembership(Knower, 99, Group, true, 1f, Knower, 0f));
        Assert.Throws<InvalidOperationException>(
            () => engine.KnowMembership(Knower, Subject, 99, true, 1f, Knower, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => engine.KnowMembership(Knower, Subject, Group, true, float.NaN, Knower, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => engine.KnowMembership(Knower, Subject, Group, true, float.PositiveInfinity, Knower, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => engine.KnowMembership(Knower, Subject, Group, true, 1f, Knower, float.NaN));

        // certainty <= 0 — не ошибка, а отказ; конечная > 1 клампится в 1.
        Assert.False(engine.KnowMembership(Knower, Subject, Group, true, 0f, Knower, 0f));
        Assert.True(engine.KnowMembership(Knower, Subject, Group, true, 1.5f, Knower, 0f));
        Assert.Equal(1f, Assert.Single(engine.RumorsOf(Knower)).Certainty, precision: 5);
    }

    [Fact]
    public void KnowMembership_ZeroLimit_NoHangingEdge()
    {
        // MaxRumorsPerNpc == 0: CommitKnowledge выполняется целиком (ребро → запись →
        // вытеснение), вытеснение удаляет ребро синхронно с записью.
        var (engine, graph) = CreateStand();
        engine.MaxRumorsPerNpc = 0;

        Assert.True(engine.KnowMembership(Knower, Subject, Group, true, 1f, Knower, 0f));

        Assert.Empty(engine.RumorsOf(Knower));
        var owner = graph.GetNode(Knower)!;
        Assert.Empty(graph.GetEdges(owner, graph.GetNode(Subject)!, graph.GetNode(Group)!));
    }

    [Fact]
    public void KnowMembership_Eviction_RemovesEdgeOfEvictedRecord()
    {
        // Лимит 1: второе знание (другая группа) вытесняет первое по времени — вместе с рёбром,
        // «висящего» ребра в графе не остаётся (S1 §4.2.2, строгий порядок CommitKnowledge).
        var (engine, graph) = CreateStand();
        const int SecondGroup = 99;
        graph.AddNode(new Node(SecondGroup));
        engine.MaxRumorsPerNpc = 1;

        Assert.True(engine.KnowMembership(Knower, Subject, Group, true, 1f, Knower, time: 0f));
        Assert.True(engine.KnowMembership(Knower, Subject, SecondGroup, true, 1f, Knower, time: 1f));

        var item = Assert.Single(engine.RumorsOf(Knower));
        Assert.Equal(SecondGroup, item.ToId);
        var owner = graph.GetNode(Knower)!;
        Assert.Empty(graph.GetEdges(owner, graph.GetNode(Subject)!, graph.GetNode(Group)!));
        Assert.NotNull(graph.GetNodeEdge(owner, graph.GetNode(Subject)!, graph.GetNode(SecondGroup)!, typeof(MembershipBelief)));
    }

    [Fact]
    public void RelayRumor_CarriesBothMembershipValues()
    {
        // Оба значения Believed передаются RelayRumor'ом: источник обязан владеть знанием
        // (ADR-006) — первичное KnowMembership создаёт такое знание. Каждое значение
        // передаём свежему слушателю: равное по силе опровержение уже владеющему слушателю
        // корректно отклоняется правилом доверия.
        var (engine, graph) = CreateStand();
        Assert.True(engine.KnowMembership(Knower, Subject, Group, true, 1f, Knower, 0f));

        foreach (int listener in new[] { 5, 6 })
        {
            graph.AddNode(new Node(listener));
            engine.RegisterNpc(listener);
        }

        var item = Assert.Single(engine.RumorsOf(Knower));
        Assert.True(engine.RelayRumor(Knower, 5, item, 1f, new RumorParameters()));

        var relayed = Assert.Single(engine.RumorsOf(5));
        Assert.True(((MembershipBelief)relayed.Relationship).IsMember);
        Assert.Equal(0.8f, relayed.Certainty, precision: 5);

        // Отрицательное убеждение передаётся тем же путём другому слушателю.
        Assert.True(engine.KnowMembership(Knower, Subject, Group, false, 1f, Knower, 2f));
        Assert.True(engine.RelayRumor(Knower, 6, Assert.Single(engine.RumorsOf(Knower)), 3f, new RumorParameters()));
        Assert.False(((MembershipBelief)Assert.Single(engine.RumorsOf(6)).Relationship).IsMember);
    }

    [Fact]
    public void Disproof_NeverTouchesObjectiveMembership()
    {
        // Субъективное опровержение не удаляет объективный MemberRelationship агента.
        var (engine, graph) = CreateStand();
        var subjectNode = graph.GetNode(Subject)!;
        var groupNode = graph.GetNode(Group)!;
        graph.AddDirectEdge(new Edge(subjectNode, groupNode, MemberRelationship.Instance));

        Assert.True(engine.KnowMembership(Knower, Subject, Group, false, 1f, Knower, 0f));

        Assert.NotNull(graph.GetEdge<MemberRelationship>(subjectNode, groupNode));
        // У знающего — косвенное убеждение, не объективное ребро у субъекта.
        var owner = graph.GetNode(Knower)!;
        Assert.NotNull(graph.GetNodeEdge(owner, subjectNode, groupNode, typeof(MembershipBelief)));
    }

    [Fact]
    public void ObjectiveMembership_DoesNotGrantSubjectiveOmniscience()
    {
        // Объективное MemberRelationship агента не делает ДРУГОГО персонажа всеведущим:
        // без собственного убеждения когнитивная единица не активна (Unknown → u = 0).
        const int Perceiver = 1, Agent = 2, UnitGroup = 3;
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var action = new ActionId(1);
        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { Perceiver, Agent })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        graph.AddNode(new Node(UnitGroup));
        graph.AddDirectEdge(new Edge(graph.GetNode(Perceiver)!, graph.GetNode(UnitGroup)!, MemberRelationship.Instance));
        graph.AddDirectEdge(new Edge(graph.GetNode(Agent)!, graph.GetNode(UnitGroup)!, MemberRelationship.Instance));
        engine.SetInitialRelation(Perceiver, Agent, new SocialRelation(0f, 0f, 0f, 0.9f));
        engine.GetState(Perceiver).Appraisal.SetPraise(action, 0.8f);

        engine.Perceive(Perceiver, GameEvent.Occurred(Agent, action, Perceiver), 0f);

        // Агент объективно в группе, но воспринимающий об этом НЕ знает → Pride нет.
        Assert.Equal(0f, engine.GetState(Perceiver).Emotions[EmotionKind.Pride]);
        Assert.Equal(0.8f, engine.GetState(Perceiver).Emotions[EmotionKind.Admiration], precision: 5);
    }

    [Fact]
    public void MembershipBelief_MatchesRespectsIsMember()
    {
        Assert.True(new MembershipBelief(true).Matches(new MembershipBelief(true)));
        Assert.False(new MembershipBelief(true).Matches(new MembershipBelief(false)));
        Assert.False(new MembershipBelief(false).Matches(MemberRelationship.Instance));
        Assert.True(MemberRelationship.Instance.Matches(MemberRelationship.Instance));
    }

    [Fact]
    public void RelationshipWeights_MembershipBeliefBothValuesWeighOne()
    {
        Assert.Equal(1f, RelationshipWeights.MembershipBelief(new MembershipBelief(true)));
        Assert.Equal(1f, RelationshipWeights.MembershipBelief(new MembershipBelief(false)));
        Assert.Equal(1f, RelationshipWeights.Default(new MembershipBelief(false)));
        Assert.Equal(0f, RelationshipWeights.Default(MemberRelationship.Instance));
    }
}
