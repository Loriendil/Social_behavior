using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;

namespace RelationshipCore.Tests.Learning;

public class RumorLearningTests
{
    private static readonly RumorParameters Parameters = new() { HopDecay = 0.8f, TrustFloor = 0.1f };

    [Fact]
    public void Relay_DegradesCertainty()
    {
        var item = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 1,
            time: 0f);

        var firstHop = item.ForRelay(newSourceId: 2, hopDecay: 0.8f, time: 1f);
        Assert.Equal(0.8f, firstHop.Certainty, precision: 5);
        Assert.Equal(2, firstHop.SourceId);

        var secondHop = firstHop.ForRelay(newSourceId: 3, hopDecay: 0.8f, time: 2f);
        Assert.Equal(0.64f, secondHop.Certainty, precision: 5);
        Assert.Equal(3, secondHop.SourceId);
    }

    [Fact]
    public void LearnWithTrust_AcceptsFromTrusted()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);

        // Alice → Bob: сильная дружба → высокое доверие.
        graph.AddDirectEdge(new Edge(alice, bob, new SocialRelation(0.8f, 0f, 0.5f, 0.5f)));

        var rumor = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 2, // Bob — источник
            time: 0f);

        bool adopted = ConnectionLearning.LearnWithTrust(graph, alice, rumor, RelationshipWeights.SocialRelation, RelationshipWeights.Trust, Parameters);

        Assert.True(adopted);
        Assert.NotNull(graph.GetNodeEdge(alice, bob, charlie));
    }

    [Fact]
    public void LearnWithTrust_RejectsFromDistrusted()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);

        // Alice → Bob: нейтрально → доверие только полу TrustFloor.
        // У Alice уже есть сильное собственное знание о паре Bob→Charlie с известной
        // силой 0.9 (получено ранее из надёжного источника) — передаём её явно, иначе
        // при ребре без записи о слухе базой была бы weight × TrustFloor (R4-C5).
        graph.AddDirectEdge(new Edge(alice, bob, SocialRelation.Neutral));
        graph.AddEdge(alice, new Edge(bob, charlie, new SocialRelation(liking: 0.9f, dominance: 0f, familiarity: 0f, solidarity: 0f)));

        var rumor = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);

        bool adopted = ConnectionLearning.LearnWithTrust(
            graph, alice, rumor, RelationshipWeights.SocialRelation, RelationshipWeights.Trust, Parameters,
            existingStrength: 0.9f);

        Assert.False(adopted);
        var current = (SocialRelation)graph.GetNodeEdge(alice, bob, charlie)!.Relationship;
        Assert.Equal(0.9f, current.Liking);
    }

    [Fact]
    public void OldLearnPath_StillWorks_WithoutTrust()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);

        var received = new Edge(bob, charlie, new SocialRelation(liking: 0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        bool adopted = ConnectionLearning.Learn(graph, alice, received, RelationshipWeights.SocialRelation);

        Assert.True(adopted);
        var stored = graph.GetNodeEdge(alice, bob, charlie);
        Assert.NotNull(stored);
        Assert.NotSame(received, stored);
        Assert.Equal(((SocialRelation)received.Relationship).Liking, ((SocialRelation)stored.Relationship).Liking, precision: 5);
    }

    [Fact]
    public void LearnWithTrust_TrustFloorAllowsWeakSource()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);

        // Alice → Bob: нулевое отношение → raw trust = 0, но TrustFloor = 0.1.
        graph.AddDirectEdge(new Edge(alice, bob, SocialRelation.Neutral));

        // Очень сильное присланное знание, даже × 0.1 превышает отсутствующее собственное.
        var rumor = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.95f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);

        bool adopted = ConnectionLearning.LearnWithTrust(graph, alice, rumor, RelationshipWeights.SocialRelation, RelationshipWeights.Trust, Parameters);

        Assert.True(adopted);
        var current = (SocialRelation)graph.GetNodeEdge(alice, bob, charlie)!.Relationship;
        Assert.Equal(0.95f, current.Liking);
    }

    [Fact]
    public void LearnWithTrust_SourceIsEnemy_RejectsRumorThatFriendWouldPass()
    {
        var rumor = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);

        // Друг: Alice → Bob с liking = +1 — доверие 0.6, слух преодолевает существующее знание
        // силы 0.2 (передаём её явно — у ребра без записи о слухе нет метаданных, R4-C5).
        var friendGraph = BuildGraph(friendLiking: 1f, addExisting: true);
        bool fromFriend = ConnectionLearning.LearnWithTrust(
            friendGraph, friendGraph.GetNode(1)!, rumor, RelationshipWeights.SocialRelation, RelationshipWeights.Trust, Parameters,
            existingStrength: 0.2f);
        Assert.True(fromFriend);

        // Враг: Alice → Bob с liking = -1 — доверие только TrustFloor (0.1), тот же слух
        // не преодолевает то же существующее знание.
        var enemyGraph = BuildGraph(friendLiking: -1f, addExisting: true);
        bool fromEnemy = ConnectionLearning.LearnWithTrust(
            enemyGraph, enemyGraph.GetNode(1)!, rumor, RelationshipWeights.SocialRelation, RelationshipWeights.Trust, Parameters,
            existingStrength: 0.2f);
        Assert.False(fromEnemy);
    }



    [Fact]
    public void LearnWithTrust_LowCertainty_RejectedWhereHighCertaintyAccepted()
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        var david = new Node(4);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);
        graph.AddNode(david);

        // Alice → Bob: дружба → доверие ≈ 0.45.
        graph.AddDirectEdge(new Edge(alice, bob, new SocialRelation(0.5f, 0f, 0f, 0f)));

        // У Alice уже есть знание о паре Charlie→David, полученное от Bobа с certainty = 1.
        graph.AddEdge(alice, new Edge(charlie, david, new SocialRelation(liking: 0.3f, dominance: 0f, familiarity: 0f, solidarity: 0f)));
        float trust = RelationshipWeights.Trust(new SocialRelation(0.5f, 0f, 0f, 0f));
        float existingStrength = 0.3f * trust * 1.0f;

        var strongRumor = new KnowledgeItem(
            fromId: 3,
            toId: 4,
            new SocialRelation(liking: 0.4f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);
        var weakRumor = new KnowledgeItem(
            fromId: 3,
            toId: 4,
            new SocialRelation(liking: 0.4f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 0.2f,
            sourceId: 2,
            time: 0f);

        bool strongAccepted = ConnectionLearning.LearnWithTrust(
            graph, alice, strongRumor, RelationshipWeights.SocialRelation, RelationshipWeights.Trust,
            new RumorParameters { TrustFloor = 0f }, existingStrength);
        bool weakAccepted = ConnectionLearning.LearnWithTrust(
            graph, alice, weakRumor, RelationshipWeights.SocialRelation, RelationshipWeights.Trust,
            new RumorParameters { TrustFloor = 0f }, existingStrength);

        Assert.True(strongAccepted);
        Assert.False(weakAccepted);
    }

    [Fact]
    public void LearnWithTrust_DifferentActionOfSamePair_CoexistsWithExisting()
    {
        // До §6 TASK_implementation_state_integrity_rev1.md этот тест назывался
        // LearnWithTrust_ExistingEdgeWithoutRumorRecord_CanStillBeOverridden и закреплял
        // дефектное поведение: слух о ДРУГОМ действии той же пары ЗАМЕНЯЛ существующее
        // знание (ключ (from, to, runtime type) не различал действия). Теперь ключ знания
        // включает факт действия: разные действия одной пары — разные знания, сосуществуют
        // и в графе, и в хранилище.
        // Существующее ребро добавлено в граф напрямую (минуя слухи): метаданных о
        // происхождении нет — для сравнения силы это не важно, т.к. присланное знание
        // описывает ДРУГОЙ факт и конфликта версий одного факта здесь нет вовсе.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        var david = new Node(4);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);
        graph.AddNode(david);

        // Alice доверяет Bob'у (trust = 0.57).
        graph.AddDirectEdge(new Edge(alice, bob, new SocialRelation(0.9f, 0f, 0f, 0f)));

        // Существующее знание «3 совершил действие 1 над 4» попало в граф минуя слухи.
        var existingKnowledge = new ActionKnowledge(agentId: 3, actionId: 1, patientId: 4);
        graph.AddEdge(alice, new Edge(charlie, david, existingKnowledge));

        var rumor = new KnowledgeItem(
            fromId: 3,
            toId: 4,
            new ActionKnowledge(agentId: 3, actionId: 2, patientId: 4),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);

        bool accepted = ConnectionLearning.LearnWithTrust(
            graph, alice, rumor, RelationshipWeights.Default, RelationshipWeights.Trust, Parameters);

        Assert.True(accepted);
        // Оба знания на месте: прежнее (действие 1) не вытеснено, новое (действие 2) добавлено.
        Assert.Same(existingKnowledge,
            graph.GetNodeEdge(alice, charlie, david, existingKnowledge)!.Relationship);
        Assert.Equal(2, ((ActionKnowledge)graph.GetNodeEdge(alice, charlie, david, rumor.Relationship)!.Relationship).ActionValue);
        Assert.Equal(2, graph.GetEdges(alice, charlie, david).Count);
    }

    [Fact]
    public void LearnWithTrust_NullExistingStrength_DoesNotUseRawWeightAsBaseline()
    {
        // existingStrength не задана → база = weight × TrustFloor × 1.0 = 0.6 × 0.2 = 0.12,
        // а не сырой вес 0.6: слух с присланным весом 0.4 × 0.45 × 1.0 = 0.18 перебивает.
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        var david = new Node(4);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);
        graph.AddNode(david);

        graph.AddDirectEdge(new Edge(alice, bob, new SocialRelation(0.5f, 0f, 0f, 0f)));
        graph.AddEdge(alice, new Edge(charlie, david, new SocialRelation(0.6f, 0f, 0f, 0f)));

        var rumor = new KnowledgeItem(
            fromId: 3,
            toId: 4,
            new SocialRelation(0.4f, 0f, 0f, 0f),
            certainty: 1.0f,
            sourceId: 2,
            time: 0f);

        bool accepted = ConnectionLearning.LearnWithTrust(
            graph, alice, rumor, RelationshipWeights.SocialRelation, RelationshipWeights.Trust,
            new RumorParameters { TrustFloor = 0.2f });

        Assert.True(accepted);
    }

    [Fact]
    public void RelayChain_EventuallyStopsBeingAccepted()
    {
        var graph = new DeepGraph();
        for (int id = 1; id <= 5; id++)
        {
            graph.AddNode(new Node(id));
        }

        // Цепочка доверия: каждый к следующему — умеренная дружба.
        for (int id = 1; id < 4; id++)
        {
            graph.AddDirectEdge(new Edge(graph.GetNode(id)!, graph.GetNode(id + 1)!, new SocialRelation(0.5f, 0f, 0f, 0f)));
        }

        var item = new KnowledgeItem(
            fromId: 4,
            toId: 5,
            new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f),
            certainty: 1.0f,
            sourceId: 3,
            time: 0f);

        bool accepted = true;
        int hops = 0;
        var current = item;
        int teller = 3;
        while (accepted && hops < 20)
        {
            int listener = teller - 1;
            if (listener < 1) break;
            var relayed = current.ForRelay(teller, Parameters.HopDecay, time: hops);
            accepted = ConnectionLearning.LearnWithTrust(
                graph, graph.GetNode(listener)!, relayed,
                RelationshipWeights.SocialRelation, RelationshipWeights.Trust, Parameters);
            if (accepted)
            {
                current = relayed;
                teller = listener;
                hops++;
            }
        }

        Assert.True(hops > 0, "Первый хоп должен быть принят");
        Assert.True(hops < 20, "Цепочка должна оборваться из-за низкой certainty раньше 20 хопов");
    }

    [Theory]
    [InlineData(-1f, 0f)]
    [InlineData(0f, 0.3f)]
    [InlineData(1f, 0.6f)]
    public void Trust_IsMonotonicAndClamped(float liking, float expectedMin)
    {
        float trust = RelationshipWeights.Trust(new SocialRelation(liking, 0f, 0f, 0f));
        Assert.True(trust >= expectedMin, $"trust={trust} при liking={liking}");
        Assert.True(trust <= 1f);
    }

    [Fact]
    public void Trust_MaximumSocialRelation_ReturnsOne()
    {
        float trust = RelationshipWeights.Trust(new SocialRelation(1f, 0f, 1f, 1f));
        Assert.Equal(1f, trust, precision: 5);
    }

    [Fact]
    public void Trust_LikingOnly_MatchesDocumentedValue()
    {
        // Зафиксированное в XML-документации значение: один только liking = +1 при нулевых
        // familiarity/solidarity даёт 0.6, а не 1.0 — полное доверие требует максимума
        // всех трёх измерений (см. Trust_MaximumSocialRelation_ReturnsOne).
        Assert.Equal(0.6f, RelationshipWeights.Trust(new SocialRelation(1f, 0f, 0f, 0f)), precision: 5);
        Assert.Equal(0f, RelationshipWeights.Trust(new SocialRelation(-1f, 0f, 0f, 0f)), precision: 5);
    }

    [Fact]
    public void Trust_NonSocialRelation_ReturnsZero()
    {
        Assert.Equal(0f, RelationshipWeights.Trust(new ActionKnowledge(1, 2, 3)));
    }

    private static DeepGraph BuildGraph(float friendLiking, bool addExisting = false)
    {
        var graph = new DeepGraph();
        var alice = new Node(1);
        var bob = new Node(2);
        var charlie = new Node(3);
        graph.AddNode(alice);
        graph.AddNode(bob);
        graph.AddNode(charlie);
        graph.AddDirectEdge(new Edge(alice, bob, new SocialRelation(friendLiking, 0f, 0f, 0f)));
        if (addExisting)
        {
            // Существующее знание весом 0.2: друг (trust=0.6) преодолеет, враг (trust=0.1) — нет.
            graph.AddEdge(alice, new Edge(bob, charlie, new SocialRelation(liking: 0.2f, dominance: 0f, familiarity: 0f, solidarity: 0f)));
        }

        return graph;
    }

    [Fact]
    public void RumorParameters_ClampsHopDecayAndTrustFloorToUnitRange()
    {
        // E4-K12: HopDecay/TrustFloor клампятся в [0,1] в init — иначе HopDecay>1 усиливал бы
        // слух при передаче, TrustFloor>1 блокировал бы принятие навсегда.
        var over = new RumorParameters { HopDecay = 2f, TrustFloor = 5f };
        Assert.Equal(1f, over.HopDecay);
        Assert.Equal(1f, over.TrustFloor);

        var under = new RumorParameters { HopDecay = -0.5f, TrustFloor = -1f };
        Assert.Equal(0f, under.HopDecay);
        Assert.Equal(0f, under.TrustFloor);

        var normal = new RumorParameters { HopDecay = 0.8f, TrustFloor = 0.1f };
        Assert.Equal(0.8f, normal.HopDecay);
        Assert.Equal(0.1f, normal.TrustFloor);
    }
}
