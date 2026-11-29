using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;
using RelationshipCore.Tests.Dynamics;

namespace RelationshipCore.Tests.Simulation;

public class SocialDynamicsEngineTests
{
    private static readonly ActionId Arrest = new(1);
    private static readonly ActionId Offer = new(2);

    private static SocialDynamicsEngine CreateEngine(out DeepGraph graph, out ActionDictionary actions)
    {
        graph = new DeepGraph();
        actions = new ActionDictionary();
        return new SocialDynamicsEngine(graph, actions);
    }

    [Fact]
    public void RegisterNpc_SameEntityIdTwice_ReturnsSameState()
    {
        // Осознанное решение: повторная регистрация идемпотентна (как Graph.AddNode) —
        // переданная личность игнорируется, чтобы не менять состояние молча. Изменить личность
        // уже созданного NPC можно явно через NpcState.Personality-сеттер (см. следующий тест).
        var engine = CreateEngine(out _, out _);

        var first = engine.RegisterNpc(1);
        var second = engine.RegisterNpc(1, new Personality(0.9f, 0.9f));

        Assert.Same(first, second);
        FloatAssertEqualPersonality(Personality.Neutral, second.Personality);
    }

    [Fact]
    public void NpcState_Personality_CanBeChangedAfterRegistration()
    {
        // Личность уже созданного NPC меняется через явный сеттер (NpcState.Personability),
        // а не через повторный RegisterNpc — осознанный выбор из RegisterNpc_SameEntityIdTwice.
        var engine = CreateEngine(out _, out _);
        var npc = engine.RegisterNpc(1);

        npc.Personality = new Personality(0.8f, -0.4f);

        FloatAssertEqualPersonality(new Personality(0.8f, -0.4f), engine.GetState(1).Personality);
    }

    [Fact]
    public void GetState_Unregistered_Throws()
    {
        var engine = CreateEngine(out _, out _);

        Assert.Throws<InvalidOperationException>(() => engine.GetState(42));
    }

    [Fact]
    public void Perceive_NegativeEventAgainstSelfInterest_ProducesFearOrDistress()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -0.8f);

        var burglar = engine.RegisterNpc(1);
        var policeman = engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        burglar.Appraisal.SetAttitude(1, 0.9f); // высокое самоуважение — арест плохого для себя события

        engine.Perceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 1, dc: 0.8f), time: 0f);

        Assert.True(burglar.Emotions[EmotionKind.Fear] > 0f);
    }

    [Fact]
    public void Perceive_UpdatesRelationTowardCounterparty()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -0.8f);

        var burglar = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        var burglarNode = new Node(1);
        var policemanNode = new Node(2);
        graph.AddNode(burglarNode);
        graph.AddNode(policemanNode);
        graph.AddCommonEdge(burglarNode, policemanNode, SocialRelation.Neutral, SocialRelation.Neutral);

        burglar.Appraisal.SetAttitude(1, 0.9f);

        engine.Perceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 1, dc: 0.8f), time: 0f);

        var relation = (SocialRelation)graph.GetEdge(burglarNode, policemanNode)!.Relationship;
        Assert.True(relation.Liking < 0f);
    }

    [Fact]
    public void Perceive_SelfCausedHarmToThirdParty_DoesNotUpdateRelationTowardVictim()
    {
        // Раунд правок 2, задача 1: раньше самопричинённая эмоция (perceiver == agent) откатывалась
        // на пациента через fallback в counterparty — perceiver, причинивший вред пациенту и
        // испытавший distress (т.к. attitude к пациенту положительное, а effect действия отрицательный),
        // ПОНИЖАЛ liking к пациенту — "обвинение жертвы". Правильно: causeId = evt.AgentId = perceiverId,
        // социальный эффект отбрасывается целиком, ребро perceiver->patient не трогается вообще.
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Offer, -0.56f);

        var agent = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        var agentNode = new Node(1);
        var patientNode = new Node(2);
        graph.AddNode(agentNode);
        graph.AddNode(patientNode);

        // agent любит пациента (Liking ребра 1→2 = 0.2), но собственное действие ему вредит.
        engine.SetInitialRelation(1, 2, new SocialRelation(0.2f, 0f, 0f, 0f));

        engine.Perceive(1, new GameEvent(agentId: 1, action: Offer, patientId: 2, dc: 1f), time: 0f);

        Assert.True(agent.Emotions[EmotionKind.Distress] > 0f); // эмоция всё равно возникает
        var relation = (SocialRelation)graph.GetEdge<SocialRelation>(agentNode, patientNode)!.Relationship;
        Assert.Equal(0.2f, relation.Liking, precision: 5); // но отношение не меняется
    }

    [Fact]
    public void Perceive_NonMonotonicTime_DoesNotRewindLastUpdateTime()
    {
        // Регрессия: DecayToTime раньше безусловно перезаписывал LastUpdateTime, даже если
        // переданное time было меньше предыдущего — следующий вызов после этого затухал бы
        // эмоции сильнее, чем реально прошло времени (см. верификацию Этапа 3, 2026-07-03).
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);

        var npc = engine.RegisterNpc(1);
        npc.Appraisal.SetAttitude(1, 1f);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        engine.Perceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 1, dc: 1f), time: 10f);
        float distressAtTen = npc.Emotions[EmotionKind.Distress];

        // Событие "из прошлого" (time=5 < 10) не должно сдвинуть LastUpdateTime назад.
        engine.Perceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 1, dc: 1f), time: 5f);

        // Следующий вызов сразу после исходного time=10 (dt=0.1) должен затухнуть лишь чуть-чуть,
        // а не так, как если бы LastUpdateTime откатился на 5 (что дало бы dt=5.1).
        engine.Perceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 1, dc: 0f), time: 10.1f);

        float expectedMinimalDecay = distressAtTen * MathF.Exp(-0.1f * 0.1f);
        Assert.True(npc.Emotions[EmotionKind.Distress] > expectedMinimalDecay - 0.05f);
    }

    [Theory]
    [InlineData(0.7f, EmotionKind.Pride)]
    [InlineData(-0.7f, EmotionKind.SelfReproach)]
    public void PrideAndSelfReproach_NeverReachSocialUpdate_ByConstruction(float praise, EmotionKind expectedKind)
    {
        // E2-A6: pride/self-reproach порождаются только при perceiver == agent, но Perceive отбрасывает
        // социальный эффект для самопричинённых эмоций. Это намеренное свойство модели:
        // эмоция есть, а ребро "к себе" не обновляется. Документируем тестом, чтобы не искали баг.
        var engine = CreateEngine(out var graph, out var actions);
        var action = new ActionId(7);
        actions.SetEffect(action, 0.5f);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        engine.SetInitialRelation(1, 2, new SocialRelation(liking: 0.3f, dominance: 0.1f, familiarity: 0f, solidarity: 0.2f));

        perceiver.Appraisal.SetAttitude(1, 0.9f);
        perceiver.Appraisal.SetPraise(action, praise);

        engine.Perceive(1, new GameEvent(agentId: 1, action, patientId: 2, dc: 1f), time: 0f);

        Assert.True(perceiver.Emotions[expectedKind] > 0f);
        var relation = (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
        Assert.Equal(0.3f, relation.Liking, precision: 5);
        Assert.Equal(0.1f, relation.Dominance, precision: 5);
        Assert.Equal(0.2f, relation.Solidarity, precision: 5);
    }

    [Fact]
    public void Perceive_SecondEventLater_DecaysEmotionsBeforeMerging()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);
        actions.SetEffect(Offer, 0f);

        var npc = engine.RegisterNpc(1);
        npc.Appraisal.SetAttitude(1, 1f);
        npc.Appraisal.SetAttitude(2, 0f);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        engine.Perceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 1, dc: 1f), time: 0f);
        float distressRightAfter = npc.Emotions[EmotionKind.Distress];

        // Второе событие ничего не меняет для distress (attitude к patient=2 равен 0), значит
        // единственный источник изменения distress между вызовами — затухание.
        engine.Perceive(1, new GameEvent(agentId: 1, action: Offer, patientId: 2, dc: 1f), time: 5f);

        Assert.True(npc.Emotions[EmotionKind.Distress] < distressRightAfter);
    }

    [Fact]
    public void ObserveExpression_ExpresserFear_IncreasesObserverDominance()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);

        var observer = engine.RegisterNpc(1);
        var expresser = engine.RegisterNpc(2);
        var observerNode = new Node(1);
        var expresserNode = new Node(2);
        graph.AddNode(observerNode);
        graph.AddNode(expresserNode);
        graph.AddCommonEdge(observerNode, expresserNode, SocialRelation.Neutral, SocialRelation.Neutral);

        expresser.Appraisal.SetAttitude(2, 1f);
        engine.Perceive(2, new GameEvent(agentId: 1, action: Arrest, patientId: 2, dc: 1f), time: 0f);

        engine.ObserveExpression(1, 2, time: 0f);

        var relation = (SocialRelation)graph.GetEdge(observerNode, expresserNode)!.Relationship;
        Assert.True(relation.Dominance > 0f);
    }

    [Fact]
    public void ObserveExpression_SubThresholdEmotion_DoesNotAffectRelation()
    {
        var engine = CreateEngine(out var graph, out var actions);
        var weakArrest = new ActionId(99);
        actions.SetEffect(weakArrest, -0.3f);

        var observer = engine.RegisterNpc(1);
        var expresser = engine.RegisterNpc(2);
        var observerNode = new Node(1);
        var expresserNode = new Node(2);
        graph.AddNode(observerNode);
        graph.AddNode(expresserNode);
        graph.AddCommonEdge(observerNode, expresserNode, SocialRelation.Neutral, SocialRelation.Neutral);

        expresser.Appraisal.SetAttitude(2, 0.5f);
        // Порог поднимается ПОСЛЕ восприятия (ADR-013, п. 5: гейт возникновения применяется к
        // вектору события, накопленное состояние не перегейчивается): эмоция 0.4 возникла при
        // пороге 0.2, затем стала «затухшим остатком» ниже нового порога 0.5.
        engine.Perceive(2, new GameEvent(agentId: 1, action: weakArrest, patientId: 2, dc: 1f), time: 0f);
        engine.Thresholds = new EmotionThresholds(activation: 0.5f, saturation: 0.9f);
        Assert.True(expresser.Emotions[EmotionKind.Distress] > 0f);
        Assert.True(expresser.Emotions[EmotionKind.Distress] < 0.5f); // ниже порога активации

        var before = (SocialRelation)graph.GetEdge(observerNode, expresserNode)!.Relationship;
        engine.ObserveExpression(1, 2, time: 0f);
        var after = (SocialRelation)graph.GetEdge(observerNode, expresserNode)!.Relationship;

        Assert.Equal(before.Dominance, after.Dominance, precision: 5);
        Assert.Equal(before.Liking, after.Liking, precision: 5);
        Assert.Equal(before.Solidarity, after.Solidarity, precision: 5);
    }

    [Fact]
    public void ObserveExpression_SuppressedFear_DoesNotRaiseObserverDominance()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);
        engine.Thresholds = new EmotionThresholds(activation: 0.05f, saturation: 0.9f);

        var observer = engine.RegisterNpc(1);
        var expresser = engine.RegisterNpc(2);
        var observerNode = new Node(1);
        var expresserNode = new Node(2);
        graph.AddNode(observerNode);
        graph.AddNode(expresserNode);
        graph.AddCommonEdge(observerNode, expresserNode, SocialRelation.Neutral, SocialRelation.Neutral);

        expresser.Appraisal.SetAttitude(2, 1f);
        engine.Perceive(2, new GameEvent(agentId: 1, action: Arrest, patientId: 2, dc: 0.5f), time: 0f);
        Assert.True(expresser.Emotions[EmotionKind.Fear] > 0f);

        // Контрольный прогон: без фильтра fear выражается и поднимает dominance наблюдателя.
        var control = (SocialRelation)graph.GetEdge(observerNode, expresserNode)!.Relationship;
        engine.ObserveExpression(1, 2, time: 0f);
        var withExpression = (SocialRelation)graph.GetEdge(observerNode, expresserNode)!.Relationship;
        Assert.True(withExpression.Dominance > control.Dominance);

        // Теперь подавляем выражение fear — dominance не должен расти дальше.
        expresser.ExpressionFilter = ExpressionFilters.Suppress(EmotionKind.Fear);
        engine.ObserveExpression(1, 2, time: 0f);
        var suppressed = (SocialRelation)graph.GetEdge(observerNode, expresserNode)!.Relationship;
        Assert.Equal(withExpression.Dominance, suppressed.Dominance, precision: 5);
    }

    [Fact]
    public void ExpressionFilter_Null_BehavesAsBefore()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);
        engine.Thresholds = new EmotionThresholds(activation: 0.05f, saturation: 0.9f);

        var observer = engine.RegisterNpc(1);
        var expresser = engine.RegisterNpc(2);
        var observerNode = new Node(1);
        var expresserNode = new Node(2);
        graph.AddNode(observerNode);
        graph.AddNode(expresserNode);
        graph.AddCommonEdge(observerNode, expresserNode, SocialRelation.Neutral, SocialRelation.Neutral);

        expresser.Appraisal.SetAttitude(2, 1f);
        engine.Perceive(2, new GameEvent(agentId: 1, action: Arrest, patientId: 2, dc: 1f), time: 0f);

        expresser.ExpressionFilter = null;
        engine.ObserveExpression(1, 2, time: 0f);

        var relation = (SocialRelation)graph.GetEdge(observerNode, expresserNode)!.Relationship;
        Assert.True(relation.Dominance > 0f);
    }

    [Fact]
    public void ObserveExpression_AboveThreshold_AffectsRelationAsBefore()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);
        engine.Thresholds = new EmotionThresholds(activation: 0.05f, saturation: 0.9f);

        var observer = engine.RegisterNpc(1);
        var expresser = engine.RegisterNpc(2);
        var observerNode = new Node(1);
        var expresserNode = new Node(2);
        graph.AddNode(observerNode);
        graph.AddNode(expresserNode);
        graph.AddCommonEdge(observerNode, expresserNode, SocialRelation.Neutral, SocialRelation.Neutral);

        expresser.Appraisal.SetAttitude(2, 1f);
        engine.Perceive(2, new GameEvent(agentId: 1, action: Arrest, patientId: 2, dc: 1f), time: 0f);

        engine.ObserveExpression(1, 2, time: 0f);

        var relation = (SocialRelation)graph.GetEdge(observerNode, expresserNode)!.Relationship;
        Assert.True(relation.Dominance > 0f);
    }

    [Fact]
    public void VisibleEmotions_GatesByActivation()
    {
        var engine = CreateEngine(out var graph, out var actions);
        var mildArrest = new ActionId(98);
        // Потенциал 0.55 — строго выше порога 0.5: гейт возникновения сравнивает строго
        // («exceeds the threshold», ADR-013 п. 3), потенциал, равный порогу, не порождает эмоцию.
        actions.SetEffect(mildArrest, -0.6f);
        engine.Thresholds = new EmotionThresholds(activation: 0.5f, saturation: 0.9f);

        var npc = engine.RegisterNpc(1);
        npc.Appraisal.SetAttitude(1, 0.5f);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        engine.Perceive(1, new GameEvent(agentId: 2, action: mildArrest, patientId: 1, dc: 1f), time: 0f);
        Assert.Equal(0.55f, npc.Emotions[EmotionKind.Distress], precision: 4);

        var visible = engine.VisibleEmotions(1, time: 0f);
        Assert.True(visible[EmotionKind.Distress] > 0f);

        engine.Thresholds = new EmotionThresholds(activation: 0.6f, saturation: 0.9f);
        visible = engine.VisibleEmotions(1, time: 0f);
        Assert.Equal(0f, visible[EmotionKind.Distress], precision: 5);
    }

    [Fact]
    public void IsOverwhelmed_TrueAboveSaturation()
    {
        var engine = CreateEngine(out var graph, out var actions);
        var mildArrest = new ActionId(97);
        actions.SetEffect(mildArrest, -0.5f);
        engine.Thresholds = new EmotionThresholds(activation: 0.1f, saturation: 0.3f);

        var npc = engine.RegisterNpc(1);
        npc.Appraisal.SetAttitude(1, 0.5f);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        engine.Perceive(1, new GameEvent(agentId: 2, action: mildArrest, patientId: 1, dc: 1f), time: 0f);
        Assert.Equal(0.5f, npc.Emotions[EmotionKind.Distress], precision: 4);

        Assert.True(engine.IsOverwhelmed(1, time: 0f));

        engine.Thresholds = new EmotionThresholds(activation: 0.1f, saturation: 0.99f);
        Assert.False(engine.IsOverwhelmed(1, time: 0f));
    }

    [Fact]
    public void ObserveExpression_MatchingDistress_IncreasesSolidarity()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);

        var alice = engine.RegisterNpc(1);
        var bob = engine.RegisterNpc(2);
        engine.RegisterNpc(3);
        var aliceNode = new Node(1);
        var bobNode = new Node(2);
        graph.AddNode(aliceNode);
        graph.AddNode(bobNode);
        graph.AddNode(new Node(3));
        graph.AddCommonEdge(aliceNode, bobNode, SocialRelation.Neutral, SocialRelation.Neutral);

        alice.Appraisal.SetAttitude(1, 1f);
        bob.Appraisal.SetAttitude(2, 1f);
        engine.Perceive(1, new GameEvent(agentId: 3, action: Arrest, patientId: 1, dc: 1f), time: 0f);
        engine.Perceive(2, new GameEvent(agentId: 3, action: Arrest, patientId: 2, dc: 1f), time: 0f);

        engine.ObserveExpression(1, 2, time: 0f);

        var relation = (SocialRelation)graph.GetEdge(aliceNode, bobNode)!.Relationship;
        Assert.True(relation.Solidarity > 0f);
        // Раздел IV-B статьи: совпадение выражаемых эмоций поднимает liking "побочным эффектом" от solidarity.
        Assert.True(relation.Liking > 0f);
    }

    [Fact]
    public void ObserveExpression_MatchingEmotionCausedByExpresser_DoesNotRaiseSolidarityOrLiking()
    {
        // Рис. 6 (III-D-3): конгруэнтность не начисляется, если переживаемая эмоция i вызвана j.
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);

        var alice = engine.RegisterNpc(1);
        var bob = engine.RegisterNpc(2);
        var aliceNode = new Node(1);
        var bobNode = new Node(2);
        graph.AddNode(aliceNode);
        graph.AddNode(bobNode);
        graph.AddCommonEdge(aliceNode, bobNode, SocialRelation.Neutral, SocialRelation.Neutral);

        alice.Appraisal.SetAttitude(1, 1f);
        bob.Appraisal.SetAttitude(2, 1f);
        // Эмоция alice вызвана bob; bob выражает то же distress.
        engine.Perceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 1, dc: 1f), time: 0f);
        engine.Perceive(2, new GameEvent(agentId: 2, action: Arrest, patientId: 2, dc: 1f), time: 0f);

        var before = (SocialRelation)graph.GetEdge(aliceNode, bobNode)!.Relationship;
        engine.ObserveExpression(1, 2, time: 0f);
        var after = (SocialRelation)graph.GetEdge(aliceNode, bobNode)!.Relationship;

        // FromObservedExpression от distress bob всё ещё может поднимать dominance, но
        // solidarity и liking от конгруэнтности не должны расти.
        FloatAssert.Approximately(before.Solidarity, after.Solidarity);
        FloatAssert.Approximately(before.Liking, after.Liking);
    }

    [Fact]
    public void ObserveExpression_IncongruentEmotions_LowersSolidarityButNotLiking()
    {
        // E2-A10: несовпадение эмоций снижает solidarity, но liking не трогает.
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);
        var offer = new ActionId(20);
        actions.SetEffect(offer, 1f);

        var alice = engine.RegisterNpc(1);
        var bob = engine.RegisterNpc(2);
        var aliceNode = new Node(1);
        var bobNode = new Node(2);
        graph.AddNode(aliceNode);
        graph.AddNode(bobNode);
        // Начинаем с положительного solidarity, чтобы clamp [0,1] не скрыл уменьшение.
        graph.AddCommonEdge(
            aliceNode,
            bobNode,
            new SocialRelation(liking: 0f, dominance: 0f, familiarity: 0f, solidarity: 0.5f),
            SocialRelation.Neutral);

        alice.Appraisal.SetAttitude(1, 1f);
        bob.Appraisal.SetAttitude(2, 1f);
        // Alice радуется, Bob страдает — несовпадение.
        engine.Perceive(1, new GameEvent(agentId: 2, action: offer, patientId: 1, dc: 1f), time: 0f);
        engine.Perceive(2, new GameEvent(agentId: 1, action: Arrest, patientId: 2, dc: 1f), time: 0f);

        var before = (SocialRelation)graph.GetEdge(aliceNode, bobNode)!.Relationship;
        engine.ObserveExpression(1, 2, time: 0f);
        var after = (SocialRelation)graph.GetEdge(aliceNode, bobNode)!.Relationship;

        Assert.True(after.Solidarity < before.Solidarity);
        FloatAssert.Approximately(before.Liking, after.Liking);
    }

    [Fact]
    public void Perceive_WhenEdgeSeededAsHistoryEdge_PreservesFullRelationHistoryWithoutEngineChanges()
    {
        // SocialDynamicsEngine.UpdateRelation всегда пишет через throwaway `new Edge(...)` — она
        // не знает и не должна знать про HistoryEdge. Если стартовое ребро создано как HistoryEdge,
        // история пишется автоматически (см. HistoryEdgeTests.DeepGraph_AddEdge_OnExistingHistoryEdge_...).
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);
        actions.SetEffect(Offer, 1f);

        var burglar = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        var burglarNode = new Node(1);
        var policemanNode = new Node(2);
        graph.AddNode(burglarNode);
        graph.AddNode(policemanNode);

        var initial = SocialRelation.Neutral;
        graph.AddDirectEdge(new HistoryEdge(burglarNode, policemanNode, initial));

        burglar.Appraisal.SetAttitude(1, 1f);
        engine.Perceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 1, dc: 1f), time: 0f);
        engine.Perceive(1, new GameEvent(agentId: 2, action: Offer, patientId: 1, dc: 1f), time: 1f);

        var stored = graph.GetEdge(burglarNode, policemanNode);
        Assert.IsType<HistoryEdge>(stored);

        var historyEdge = (HistoryEdge)stored!;
        Assert.Equal(3, historyEdge.Count); // начальное + 2 апдейта от Perceive
        Assert.Same(initial, historyEdge.History[0]);
        Assert.Equal(historyEdge.Relationship, graph.GetEdge<SocialRelation>(burglarNode, policemanNode)!.Relationship);
    }

    [Theory]
    [InlineData(0.6f, EmotionKind.Joy)]
    [InlineData(-0.6f, EmotionKind.Distress)]
    public void Perceive_AttitudeTowardArbitraryPatient_TriggersJoyOrDistressFamily(float attitudeTowardPatient, EmotionKind expectedKind)
    {
        // Attitude воспринимающего к ПАЦИЕНТУ события (NPC) выводится из Liking ребра
        // perceiver → patient (статья, III-A-2).
        const int perceiverId = 1;
        const int agentId = 2;
        const int patientId = 3;
        var action = new ActionId(1);

        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(action, 0.7f);

        var perceiver = engine.RegisterNpc(perceiverId);
        engine.RegisterNpc(agentId);
        engine.RegisterNpc(patientId);
        graph.AddNode(new Node(perceiverId));
        graph.AddNode(new Node(agentId));
        graph.AddNode(new Node(patientId));

        engine.SetInitialRelation(perceiverId, patientId, new SocialRelation(attitudeTowardPatient, 0f, 0f, 0f));

        engine.Perceive(perceiverId, new GameEvent(agentId, action, patientId, dc: 1f), time: 0f);

        Assert.True(perceiver.Emotions[expectedKind] > 0f);
    }

    [Fact]
    public void Perceive_NegativePraiseFromOtherAgent_ReproachIncreasesDominanceTowardAgent()
    {
        // Задача 2: praise субъективен (Appraisal.GetPraise), а не часть ActionDictionary. Reproach (рис. 5,
        // DominancePositive) поднимает dominance перцевера над агентом действия.
        var engine = CreateEngine(out var graph, out var actions);
        var action = new ActionId(5);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral, SocialRelation.Neutral);

        perceiver.Appraisal.SetPraise(action, -0.7f);

        engine.Perceive(1, new GameEvent(agentId: 2, action, patientId: 3, dc: 1f), time: 0f);

        Assert.True(perceiver.Emotions[EmotionKind.Reproach] > 0f);
        var relation = (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
        Assert.True(relation.Dominance > 0f);
    }

    [Fact]
    public void Perceive_PositivePraiseFromOtherAgent_AdmirationDecreasesDominanceTowardAgent()
    {
        var engine = CreateEngine(out var graph, out var actions);
        var action = new ActionId(5);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral, SocialRelation.Neutral);

        perceiver.Appraisal.SetPraise(action, 0.7f);

        engine.Perceive(1, new GameEvent(agentId: 2, action, patientId: 3, dc: 1f), time: 0f);

        Assert.True(perceiver.Emotions[EmotionKind.Admiration] > 0f);
        var relation = (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
        Assert.True(relation.Dominance < 0f);
    }

    [Fact]
    public void PerceiveRumor_BlameworthyAction_ProducesReproachTowardAgent()
    {
        // E2-A7: слух с certainty<1 должен порождать attribution-эмоции (reproach/admiration/pride/self-reproach),
        // масштабированные на certainty. Иначе половина модели атрибуции теряется.
        var engine = CreateEngine(out var graph, out var actions);
        var action = new ActionId(6);
        actions.SetEffect(action, 0f); // эффект нейтрален — важен только praise

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        engine.RegisterNpc(3);
        engine.RegisterNpc(4); // источник слуха
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddNode(new Node(3));
        graph.AddNode(new Node(4));

        // Доверие к источнику слуха — положительное, иначе слух отвергнётся.
        engine.SetInitialRelation(1, 4, new SocialRelation(liking: 0.8f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral, SocialRelation.Neutral);

        perceiver.Appraisal.SetPraise(action, -0.7f);

        var rumor = new KnowledgeItem(
            fromId: 2,
            toId: 3,
            relationship: new ActionKnowledge(agentId: 2, actionId: action.Value, patientId: 3),
            certainty: 0.8f,
            sourceId: 4,
            time: 0f);

        bool accepted = engine.PerceiveRumor(1, rumor, 0f);

        Assert.True(accepted);
        Assert.True(perceiver.Emotions[EmotionKind.Reproach] > 0f);
        var relation = (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
        Assert.True(relation.Dominance > 0f);
    }

    [Fact]
    public void Perceive_AndObserveExpression_NeverChangeFamiliarity()
    {
        // Задача 4: familiarity заморожена — ни Perceive, ни ObserveExpression не должны сдвигать
        // её ни на сколько, независимо от силы вызванных эмоций.
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);

        var alice = engine.RegisterNpc(1);
        var bob = engine.RegisterNpc(2);
        var aliceNode = new Node(1);
        var bobNode = new Node(2);
        graph.AddNode(aliceNode);
        graph.AddNode(bobNode);
        graph.AddCommonEdge(aliceNode, bobNode, SocialRelation.Neutral, SocialRelation.Neutral);

        alice.Appraisal.SetAttitude(1, 1f);
        bob.Appraisal.SetAttitude(2, 1f);

        engine.Perceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 1, dc: 1f), time: 0f);
        engine.ObserveExpression(1, 2, time: 0f);

        var relation = (SocialRelation)graph.GetEdge(aliceNode, bobNode)!.Relationship;
        Assert.Equal(0f, relation.Familiarity);
    }

    [Fact]
    public void TryGetState_Registered_ReturnsTrueAndState()
    {
        var engine = CreateEngine(out _, out _);
        var registered = engine.RegisterNpc(1);

        bool ok = engine.TryGetState(1, out var state);

        Assert.True(ok);
        Assert.Same(registered, state);
    }

    [Fact]
    public void TryGetState_Unregistered_ReturnsFalse()
    {
        var engine = CreateEngine(out _, out _);

        bool ok = engine.TryGetState(42, out var state);

        Assert.False(ok);
        Assert.Null(state);
    }

    [Fact]
    public void RegisteredNpcIds_ReturnsOrderedIds()
    {
        var engine = CreateEngine(out _, out _);
        engine.RegisterNpc(5);
        engine.RegisterNpc(1);
        engine.RegisterNpc(3);

        Assert.Equal(new[] { 1, 3, 5 }, engine.RegisteredNpcIds);
    }

    [Fact]
    public void AdvanceTo_DecaysAllNpcs()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);

        var first = engine.RegisterNpc(1);
        var second = engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        first.Appraisal.SetAttitude(1, 1f);
        engine.Perceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 1, dc: 1f), time: 0f);
        float distressBefore = first.Emotions[EmotionKind.Distress];

        engine.AdvanceTo(5f);

        Assert.True(first.Emotions[EmotionKind.Distress] < distressBefore);
        Assert.Equal(5f, first.LastUpdateTime);
        Assert.Equal(5f, second.LastUpdateTime);
    }

    [Fact]
    public void SetInitialRelation_CreatesDirectEdge()
    {
        var engine = CreateEngine(out var graph, out _);
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);

        engine.SetInitialRelation(1, 2, new SocialRelation(0.5f, -0.3f, 0.1f, 0.2f));

        var edge = graph.GetEdge<SocialRelation>(graph.GetNode(1)!, graph.GetNode(2)!);
        Assert.NotNull(edge);
        var relation = (SocialRelation)edge!.Relationship;
        Assert.Equal(0.5f, relation.Liking, precision: 5);
        Assert.Equal(-0.3f, relation.Dominance, precision: 5);
        Assert.Equal(0.1f, relation.Familiarity, precision: 5);
        Assert.Equal(0.2f, relation.Solidarity, precision: 5);
    }

    [Fact]
    public void RemoveNpc_RemovesStateNodeEdgesAndRumors()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);

        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral, SocialRelation.Neutral);

        engine.ReceiveRumor(1, new KnowledgeItem(2, 1, SocialRelation.Neutral, 1f, 2, 0f), 0f);
        Assert.Single(engine.RumorsOf(1));

        bool removed = engine.RemoveNpc(1);

        Assert.True(removed);
        Assert.False(engine.TryGetState(1, out _));
        Assert.Null(graph.GetNode(1));
        Assert.Empty(engine.RumorsOf(1));
        Assert.Empty(graph.GetDirectEdges(graph.GetNode(2)!));
    }

    [Fact]
    public void RemoveNpc_RemovesIncomingEdgesFromOtherNodes()
    {
        var engine = CreateEngine(out var graph, out _);
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddDirectEdge(new Edge(graph.GetNode(2)!, graph.GetNode(1)!, new SocialRelation(0.5f, 0f, 0f, 0f)));

        engine.RemoveNpc(1);

        Assert.Empty(graph.GetDirectEdges(graph.GetNode(2)!));
    }

    [Fact]
    public void RemoveNpc_RemovesIndirectEdgesMentioningIt()
    {
        var engine = CreateEngine(out var graph, out _);
        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        engine.RegisterNpc(3);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddNode(new Node(3));
        // Косвенное ребро у узла 3: "знание 3: 1 -> 2".
        graph.AddEdge(graph.GetNode(3)!, new Edge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral));

        engine.RemoveNpc(1);

        Assert.Empty(graph.GetEdges(graph.GetNode(3)!));
    }

    [Fact]
    public void RemoveNpc_Twice_ReturnsFalseSecondTime()
    {
        var engine = CreateEngine(out var graph, out _);
        engine.RegisterNpc(1);
        graph.AddNode(new Node(1));

        Assert.True(engine.RemoveNpc(1));
        Assert.False(engine.RemoveNpc(1));
    }

    [Fact]
    public void TryPerceive_Valid_ReturnsTrue()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);

        var npc = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        npc.Appraisal.SetAttitude(1, 0.5f);

        bool ok = engine.TryPerceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 1, dc: 1f), 0f, out string error);

        Assert.True(ok);
        Assert.Empty(error);
        Assert.True(npc.Emotions[EmotionKind.Distress] > 0f);
    }

    [Fact]
    public void TryPerceive_UnregisteredPerceiver_ReturnsFalse()
    {
        var engine = CreateEngine(out _, out _);

        bool ok = engine.TryPerceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 1, dc: 1f), 0f, out string error);

        Assert.False(ok);
        Assert.Contains("NPC 1 не зарегистрирован", error);
    }

    [Fact]
    public void TryPerceive_MissingPatient_ReturnsFalse()
    {
        var engine = CreateEngine(out _, out _);
        engine.RegisterNpc(1);

        bool ok = engine.TryPerceive(1, new GameEvent(agentId: 2, action: Arrest, patientId: 42, dc: 1f), 0f, out string error);

        Assert.False(ok);
        Assert.Contains("пациента 42", error);
    }

    [Fact]
    public void TryPerceive_MissingAgent_ReturnsFalse()
    {
        var engine = CreateEngine(out var graph, out _);
        engine.RegisterNpc(1);
        graph.AddNode(new Node(1));

        bool ok = engine.TryPerceive(1, new GameEvent(agentId: 42, action: Arrest, patientId: 1, dc: 1f), 0f, out string error);

        Assert.False(ok);
        Assert.Contains("агента 42", error);
    }

    [Fact]
    public void Perceive_NoAgent_TriggersEmotionButNoRelationEdge()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -0.8f);

        var npc = engine.RegisterNpc(1);
        graph.AddNode(new Node(1));
        npc.Appraisal.SetAttitude(1, 0.9f);

        engine.Perceive(1, new GameEvent(GameEvent.NoAgent, Arrest, patientId: 1, dc: 1f), time: 0f);

        Assert.True(npc.Emotions[EmotionKind.Distress] > 0f);
        Assert.Null(graph.GetNode(GameEvent.NoAgent));
        Assert.Empty(graph.GetDirectEdges(graph.GetNode(1)!));
    }

    [Fact]
    public void Perceive_UnknownAgent_TriggersEmotionButNoRelationEdge()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -0.8f);

        var npc = engine.RegisterNpc(1);
        graph.AddNode(new Node(1));
        npc.Appraisal.SetAttitude(1, 0.9f);

        engine.Perceive(1, new GameEvent(GameEvent.UnknownAgent, Arrest, patientId: 1, dc: 1f), time: 0f);

        Assert.True(npc.Emotions[EmotionKind.Distress] > 0f);
        Assert.Null(graph.GetNode(GameEvent.UnknownAgent));
        Assert.Empty(graph.GetDirectEdges(graph.GetNode(1)!));
    }

    [Fact]
    public void Perceive_NoAgent_DoesNotThrowWhenNodeMissing()
    {
        var engine = CreateEngine(out _, out var actions);
        actions.SetEffect(Arrest, -0.8f);

        var npc = engine.RegisterNpc(1);
        npc.Appraisal.SetAttitude(1, 0.9f);

        var exception = Record.Exception(() =>
            engine.Perceive(1, new GameEvent(GameEvent.NoAgent, Arrest, patientId: 1, dc: 1f), time: 0f));

        Assert.Null(exception);
        Assert.True(npc.Emotions[EmotionKind.Distress] > 0f);
    }

    [Fact]
    public void RelayAndPerceive_Accepted_Perceived()
    {
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -1f);

        engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral, SocialRelation.Neutral);

        // Ненулевое отношение, иначе weight=0 и ReceiveRumor отвергнет слух правилом
        // «больший вес побеждает» при равенстве (Neutral уже на ребре 1→2).
        var item = new KnowledgeItem(1, 2, new SocialRelation(0.5f, 0f, 0f, 0f), 1f, 1, 0f);
        // Teller 1 должен владеть слухом до ретрансляции (E2-B6: валидация владения).
        Assert.True(engine.ReceiveRumor(1, item, 0f));
        bool ok = engine.RelayAndPerceive(1, 2, item, 0f, out bool accepted);

        Assert.True(ok);
        Assert.True(accepted);
        var rumor = Assert.Single(engine.RumorsOf(2));
        Assert.Equal(0.8f, rumor.Certainty, precision: 5);
    }

    [Fact]
    public void ActionDictionary_Remove_ExistingAndMissing()
    {
        var actions = new ActionDictionary();
        actions.SetEffect(Arrest, -0.5f);

        Assert.True(actions.Remove(Arrest));
        Assert.Equal(0f, actions.GetEffect(Arrest));
        Assert.False(actions.Remove(Arrest));
    }

    private static void FloatAssertEqualPersonality(Personality expected, Personality actual)
    {
        Assert.Equal(expected.Extraversion, actual.Extraversion);
        Assert.Equal(expected.Neuroticism, actual.Neuroticism);
    }

    [Fact]
    public void Perceive_CauseNodeMissing_RegistersItImplicitly()
    {
        // E4-K6: ранее UpdateRelation тихо возвращал false, если узел causeId отсутствовал в графе,
        // и ребро отношения не создавалось — диссонанс с AddEdge, который узлы регистрирует неявно.
        // Теперь политика единая: узел создаётся и регистрируется, ребро строится.
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(Arrest, -0.8f);

        engine.RegisterNpc(1);
        graph.AddNode(new Node(1));
        // Узел causeId (2) НЕ добавляем намеренно.
        // Attitude к себе, чтобы событие породило эмоцию: с нулевым результатом вычисления
        // производное ребро больше не создаётся (TASK_edge_lifecycle_core_rev4.md, Д1а).
        engine.GetState(1).Appraisal.SetAttitude(1, 0.9f);
        engine.GetState(1).Appraisal.SetAttitude(2, 0.9f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, Arrest, patientId: 1), time: 0f);

        // Узел 2 создан неявно, ребро 1→2 построено.
        Assert.NotNull(graph.GetNode(2));
        var edge = graph.GetEdge<SocialRelation>(graph.GetNode(1)!, graph.GetNode(2)!);
        Assert.NotNull(edge);
    }

    // ===================== Составные эмоции (OCC-2e, таблица 7.2; этап A, шаг 3) =====================

    // Общая конфигурация пары "атрибуция + последствие" от одного события: агент 2 действует
    // на пациента 1 (сам перцевер, attitude к себе = 0.9 из Appraisal). Числа выбраны так,
    // чтобы родители попадали внутрь [0,1] без клампа: distress/joy = avg(0.9, 0.8) = 0.85,
    // attribution = |praise| = 0.7, составная = noisy-OR(0.7, 0.85) = 0.955 (ADR-010, ред. 2026-09-30).
    private static readonly ActionId BlameworthyAct = new(50);
    private static readonly ActionId PraiseworthyAct = new(51);

    [Fact]
    public void Perceive_AdmirationAndJoy_ProduceGratitude()
    {
        // §5 тест 7: чужое похвальное действие с пользой для самого перцевера →
        // admiration (praise > 0) + joy (effect > 0, attitude > 0) → gratitude = noisy-OR родителей.
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(PraiseworthyAct, 0.8f);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral, SocialRelation.Neutral);

        perceiver.Appraisal.SetAttitude(1, 0.9f);
        perceiver.Appraisal.SetPraise(PraiseworthyAct, 0.7f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, PraiseworthyAct, patientId: 1), time: 0f);

        FloatAssert.Approximately(0.7f, perceiver.Emotions[EmotionKind.Admiration]);
        FloatAssert.Approximately(0.85f, perceiver.Emotions[EmotionKind.Joy]);
        FloatAssert.Approximately(0.955f, perceiver.Emotions[EmotionKind.Gratitude]);
    }

    [Fact]
    public void Perceive_ReproachAndDistress_ProduceAnger()
    {
        // §5 тест 8: чужое предосудительное действие ПРОТИВ перцевера →
        // reproach (praise < 0) + distress (effect < 0, attitude > 0) → anger = noisy-OR родителей.
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(BlameworthyAct, -0.8f);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral, SocialRelation.Neutral);

        perceiver.Appraisal.SetAttitude(1, 0.9f);
        perceiver.Appraisal.SetPraise(BlameworthyAct, -0.7f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, BlameworthyAct, patientId: 1), time: 0f);

        FloatAssert.Approximately(0.7f, perceiver.Emotions[EmotionKind.Reproach]);
        FloatAssert.Approximately(0.85f, perceiver.Emotions[EmotionKind.Distress]);
        FloatAssert.Approximately(0.955f, perceiver.Emotions[EmotionKind.Anger]);
    }

    [Fact]
    public void Perceive_PrideAndJoy_ProduceSelfSatisfaction()
    {
        // §5 тест 9: очевидец — сам агент похвального действия с полезным эффектом → pride + joy.
        // Пациент 3 — не-NPC сущность, attitude к ней берётся из Appraisal.
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(PraiseworthyAct, 0.8f);

        var perceiver = engine.RegisterNpc(1);
        graph.AddNode(new Node(1));

        perceiver.Appraisal.SetAttitude(3, 0.9f);
        perceiver.Appraisal.SetPraise(PraiseworthyAct, 0.7f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 1, PraiseworthyAct, patientId: 3), time: 0f);

        FloatAssert.Approximately(0.7f, perceiver.Emotions[EmotionKind.Pride]);
        FloatAssert.Approximately(0.85f, perceiver.Emotions[EmotionKind.Joy]);
        FloatAssert.Approximately(0.955f, perceiver.Emotions[EmotionKind.SelfSatisfaction]);
    }

    [Fact]
    public void Perceive_SelfReproachAndDistress_ProduceSelfAnger()
    {
        // §5 тест 10: очевидец — сам агент предосудительного действия с вредным эффектом →
        // self-reproach + distress → self-anger (OCC-1e: remorse).
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(BlameworthyAct, -0.8f);

        var perceiver = engine.RegisterNpc(1);
        graph.AddNode(new Node(1));

        perceiver.Appraisal.SetAttitude(3, 0.9f);
        perceiver.Appraisal.SetPraise(BlameworthyAct, -0.7f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 1, BlameworthyAct, patientId: 3), time: 0f);

        FloatAssert.Approximately(0.7f, perceiver.Emotions[EmotionKind.SelfReproach]);
        FloatAssert.Approximately(0.85f, perceiver.Emotions[EmotionKind.Distress]);
        FloatAssert.Approximately(0.955f, perceiver.Emotions[EmotionKind.SelfAnger]);
    }

    [Fact]
    public void Perceive_ReproachWithoutDistress_NoAnger()
    {
        // §5 тест 11: есть reproach, но attitude к пациенту нулевой → distress не возникает,
        // составная anger обязана остаться нулевой (условие «обе родительские строго > 0»).
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(BlameworthyAct, -0.8f);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        perceiver.Appraisal.SetPraise(BlameworthyAct, -0.7f);
        // Attitude к пациенту 3 не задаётся → 0 → ветка desirability не отрабатывает.

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, BlameworthyAct, patientId: 3), time: 0f);

        Assert.True(perceiver.Emotions[EmotionKind.Reproach] > 0f);
        Assert.Equal(0f, perceiver.Emotions[EmotionKind.Distress]);
        Assert.Equal(0f, perceiver.Emotions[EmotionKind.Anger]);
    }

    [Fact]
    public void Perceive_DistressWithoutPraise_NoAnger()
    {
        // §5 тест 12: есть distress, но praise == 0 → reproach не возникает, anger нулевой.
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(BlameworthyAct, -0.8f);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        perceiver.Appraisal.SetAttitude(1, 0.9f);
        // Praise не задаётся → 0 → attribution-эмоция не порождается.

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, BlameworthyAct, patientId: 1), time: 0f);

        Assert.True(perceiver.Emotions[EmotionKind.Distress] > 0f);
        Assert.Equal(0f, perceiver.Emotions[EmotionKind.Reproach]);
        Assert.Equal(0f, perceiver.Emotions[EmotionKind.Anger]);
    }

    [Fact]
    public void Perceive_NeuroticPersonality_AmplifiesAngerCompoundMoreThanNeutral()
    {
        // §5 тест 13: составная считается ПОСЛЕ модуляции личностью. Нейротизм усиливает
        // distress (родителя anger), reproach не модулируется — значит anger нейротика
        // строго больше anger нейтральной личности на том же событии.
        // Значения занижены (0.6/0.5/0.5), чтобы усиленный distress не упёрся в кламп [0,1]:
        // нейтральная: distress = avg(0.6, 0.5) = 0.55 → anger = noisy-OR(0.5, 0.55) = 0.775;
        // нейротик 0.8: distress = 0.55 * 1.4 = 0.77 → anger = noisy-OR(0.5, 0.77) = 0.885.
        float angerNeutral = PerceiveBlameworthyForAnger(Personality.Neutral);
        float angerNeurotic = PerceiveBlameworthyForAnger(new Personality(extraversion: 0f, neuroticism: 0.8f));

        FloatAssert.Approximately(0.775f, angerNeutral);
        FloatAssert.Approximately(0.885f, angerNeurotic);
        Assert.True(angerNeurotic > angerNeutral);
    }

    private static float PerceiveBlameworthyForAnger(Personality personality)
    {
        var engine = CreateEngine(out var graph, out var actions);
        var action = new ActionId(53);
        actions.SetEffect(action, -0.5f);

        var perceiver = engine.RegisterNpc(1, personality);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        perceiver.Appraisal.SetAttitude(1, 0.6f);
        perceiver.Appraisal.SetPraise(action, -0.5f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, action, patientId: 1), time: 0f);
        return perceiver.Emotions[EmotionKind.Anger];
    }

    [Fact]
    public void Perceive_ParentsFromDifferentEvents_DoNotFabricateAnger()
    {
        // §5 тест 14 (инвариант И-2, главный страж размещения AddCompounds): составная
        // вычисляется только из вектора ОДНОГО события. Событие 1 (t=0) даёт только reproach,
        // событие 2 (t=1) — только distress; в накопленном векторе оба родителя ненулевые
        // одновременно, но anger возникнуть НЕ должен.
        var engine = CreateEngine(out var graph, out var actions);
        var reproachOnlyAction = new ActionId(54); // effect 0 + attitude к пациенту 0 → только attribution
        var distressOnlyAction = new ActionId(55); // без praise → только desirability
        actions.SetEffect(distressOnlyAction, -0.8f);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        perceiver.Appraisal.SetPraise(reproachOnlyAction, -0.7f);
        perceiver.Appraisal.SetAttitude(1, 0.9f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, reproachOnlyAction, patientId: 3), time: 0f);
        engine.Perceive(1, GameEvent.Occurred(agentId: 2, distressOnlyAction, patientId: 1), time: 1f);

        Assert.True(perceiver.Emotions[EmotionKind.Reproach] > 0f); // затухший, но ненулевой
        Assert.True(perceiver.Emotions[EmotionKind.Distress] > 0f);
        Assert.Equal(0f, perceiver.Emotions[EmotionKind.Anger]);
    }

    [Fact]
    public void Perceive_CompoundParentsRemainInVector()
    {
        // §5 тест 15: оба родителя выше порога активации и потому остаются в состоянии вместе
        // с составной. Это НЕ общее правило «родители остаются в векторе» (снято ADR-010 ред.
        // 2026-09-30): переживание каждого родителя решает гейт независимо (см. следующий тест).
        var engine = CreateEngine(out var graph, out var actions);
        actions.SetEffect(BlameworthyAct, -0.8f);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        perceiver.Appraisal.SetAttitude(1, 0.9f);
        perceiver.Appraisal.SetPraise(BlameworthyAct, -0.7f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, BlameworthyAct, patientId: 1), time: 0f);

        Assert.True(perceiver.Emotions[EmotionKind.Reproach] > 0f);
        Assert.True(perceiver.Emotions[EmotionKind.Distress] > 0f);
        Assert.True(perceiver.Emotions[EmotionKind.Anger] > 0f);
    }

    [Fact]
    public void Perceive_BothParentsSubThreshold_CompoundAngerEmergesAlone()
    {
        // Последствие П3 (ADR-010, ред. 2026-09-30): составная возникает из конъюнкции условий
        // при обоих ПОДПОРОГОВЫХ родителях — noisy-OR(0.15, 0.15) = 0.2775 > 0.2, при среднем
        // (старое правило) было бы 0.15 и anger не возник бы. Родители в состояние не попадают:
        // гейт возникновения решает по каждому типу независимо (ADR-013, п. 4).
        var engine = CreateEngine(out var graph, out var actions);
        var action = new ActionId(58);
        actions.SetEffect(action, -0.3f);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));

        perceiver.Appraisal.SetAttitude(1, 0.3f);
        perceiver.Appraisal.SetPraise(action, -0.3f);

        // Certainty 0.5: distress = avg(0.3, 0.3) × 0.5 = 0.15, reproach = 0.3 × 0.5 = 0.15.
        engine.Perceive(1, new GameEvent(2, action, 1, EventStatus.Occurred, certainty: 0.5f), time: 0f);

        Assert.Equal(0f, perceiver.Emotions[EmotionKind.Reproach]);
        Assert.Equal(0f, perceiver.Emotions[EmotionKind.Distress]);
        FloatAssert.Approximately(0.2775f, perceiver.Emotions[EmotionKind.Anger]);
    }

    [Fact]
    public void PerceiveRumor_BlameworthyActionAgainstPerceiver_ProducesAngerWeakerThanEyewitness()
    {
        // §5 тест 16 (решение 4): слух о предосудительном действии ПРОТИВ самого перцевера
        // (patientId = 1 — обязательно, иначе attitude к постороннему пациенту нулевой и
        // distress не возникает) даёт обоих родителей, ослабленных certainty = 0.8:
        // distress = avg(0.9, 0.8) * 0.8 = 0.68, reproach = 0.7 * 0.8 = 0.56 →
        // anger = noisy-OR(0.56, 0.68) = 0.8592, строго меньше anger очевидца того же действия
        // при dc = 1 (0.955). При noisy-OR составная из слуха ослабляется меньше
        // пропорционального (0.8592/0.955 = 90 % вместо 80 %, ADR-010 ред. 2026-09-30).
        float rumorAnger = PerceiveBlameworthyAction(viaRumor: true);
        float eyewitnessAnger = PerceiveBlameworthyAction(viaRumor: false);

        Assert.True(rumorAnger > 0f);
        Assert.True(rumorAnger < eyewitnessAnger);
        FloatAssert.Approximately(0.8592f, rumorAnger);
        FloatAssert.Approximately(0.955f, eyewitnessAnger);
    }

    private static float PerceiveBlameworthyAction(bool viaRumor)
    {
        var engine = CreateEngine(out var graph, out var actions);
        var action = new ActionId(56);
        actions.SetEffect(action, -0.8f);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        engine.RegisterNpc(4); // источник слуха
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddNode(new Node(4));
        graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral, SocialRelation.Neutral);

        perceiver.Appraisal.SetAttitude(1, 0.9f);
        perceiver.Appraisal.SetPraise(action, -0.7f);

        if (viaRumor)
        {
            // Доверие к источнику положительное, иначе слух отвергается до правил
            // (как в PerceiveRumor_BlameworthyAction_ProducesReproachTowardAgent).
            engine.SetInitialRelation(1, 4, new SocialRelation(liking: 0.8f, dominance: 0f, familiarity: 0f, solidarity: 0f));

            var rumor = new KnowledgeItem(
                fromId: 2,
                toId: 1,
                relationship: new ActionKnowledge(agentId: 2, actionId: action.Value, patientId: 1),
                certainty: 0.8f,
                sourceId: 4,
                time: 0f);

            Assert.True(engine.PerceiveRumor(1, rumor, 0f));
        }
        else
        {
            engine.Perceive(1, GameEvent.Occurred(agentId: 2, action, patientId: 1), time: 0f);
        }

        return perceiver.Emotions[EmotionKind.Anger];
    }

    [Theory]
    [InlineData(EmotionKind.Gratification)]
    [InlineData(EmotionKind.FearsConfirmed)]
    [InlineData(EmotionKind.HappyFor)]
    [InlineData(EmotionKind.SorryFor)]
    [InlineData(EmotionKind.Resentment)]
    [InlineData(EmotionKind.Schadenfreude)]
    [InlineData(EmotionKind.Affection)]
    [InlineData(EmotionKind.Enmity)]
    [InlineData(EmotionKind.Appreciation)]
    [InlineData(EmotionKind.Distaste)]
    public void InertKinds_RemainZeroAfterEventsObservationAndRumors(EmotionKind inertKind)
    {
        // §5 тест 20: десять типов, помеченных [этап B/C/D], не имеют триггеров на этапе A —
        // произвольный сценарий из событий, наблюдений и слухов обязан оставить их нулевыми.
        var engine = CreateEngine(out var graph, out var actions);
        var action = new ActionId(57);
        actions.SetEffect(action, -0.8f);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        engine.RegisterNpc(4);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddNode(new Node(4));
        graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral, SocialRelation.Neutral);

        perceiver.Appraisal.SetAttitude(1, 0.9f);
        perceiver.Appraisal.SetPraise(action, -0.7f);

        // Слух, событие (даёт distress/reproach/anger), наблюдение выражения — полный набор каналов.
        // Слух идёт ПЕРВЫМ: после R6-A1 прямое восприятие события записывает знание очевидца
        // (certainty 1.0), и более слабый слух о той же паре был бы уже отвергнут.
        engine.SetInitialRelation(1, 4, new SocialRelation(liking: 0.8f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        var rumor = new KnowledgeItem(
            fromId: 2,
            toId: 1,
            relationship: new ActionKnowledge(agentId: 2, actionId: action.Value, patientId: 1),
            certainty: 0.8f,
            sourceId: 4,
            time: 0f);
        Assert.True(engine.PerceiveRumor(1, rumor, 0f));
        engine.Perceive(1, GameEvent.Occurred(agentId: 2, action, patientId: 1), time: 1f);
        engine.ObserveExpression(1, 2, time: 2f);

        Assert.Equal(0f, perceiver.Emotions[inertKind]);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void AdvanceTo_NonFiniteTime_Throws(float time)
    {
        // C11 аудита: нефинитное время отклоняется явно, а не молча игнорируется.
        var graph = new DeepGraph();
        var engine = new SocialDynamicsEngine(graph, new ActionDictionary());
        graph.AddNode(new Node(1));
        engine.RegisterNpc(1);

        Assert.Throws<ArgumentOutOfRangeException>(() => engine.AdvanceTo(time));
    }

    [Fact]
    public void RegisterNpc_NoAgentSentinel_Throws()
    {
        // C11 аудита: служебные идентификаторы NoAgent/UnknownAgent не бывают узлами.
        var engine = new SocialDynamicsEngine(new DeepGraph(), new ActionDictionary());

        Assert.Throws<ArgumentOutOfRangeException>(() => engine.RegisterNpc(GameEvent.NoAgent));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.RegisterNpc(GameEvent.UnknownAgent));
    }
}
