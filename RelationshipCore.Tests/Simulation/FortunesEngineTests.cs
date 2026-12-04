using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;
using RelationshipCore.Tests.Dynamics;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Движковый уровень этапа C (TASK_GLM_stageC_fortunes_rev1.md §8.2): гейт 0.2 на
/// Fortunes-потенциалах, причины = PatientId (включая NoAgent/UnknownAgent), слух —
/// однократный масштаб и Merit слушателя, каскад RemoveNpc/RemoveObject, неизменность
/// дельт отношений, границы ветви при переопределениях.
/// </summary>
public class FortunesEngineTests
{
    private const int PerceiverId = 1;
    private const int FriendId = 2;
    private const int ActorId = 3;
    private const int StrangerId = 4;

    private static (SocialDynamicsEngine Engine, DeepGraph Graph) CreateStand()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { PerceiverId, FriendId, ActorId, StrangerId })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        return (engine, graph);
    }

    [Fact]
    public void Gate_PotentialExactlyAtThreshold_NotExperienced()
    {
        // ADR-013: строгое сравнение. √(0.04·1.0) = 0.2 ровно — потенциал есть,
        // переживания нет.
        var (engine, _) = CreateStand();
        var action = new ActionId(1);
        engine.Actions.SetEffect(action, 1f);
        engine.SetInitialRelation(PerceiverId, FriendId, new SocialRelation(0.04f, 0f, 0f, 0f));

        engine.Perceive(PerceiverId, GameEvent.Occurred(ActorId, action, FriendId), 0f, out var potential);

        Assert.Equal(0.2f, potential[EmotionKind.HappyFor], precision: 6);
        Assert.Equal(0f, engine.GetState(PerceiverId).Emotions[EmotionKind.HappyFor]);
    }

    [Fact]
    public void Gate_PotentialAboveThreshold_Experienced()
    {
        var (engine, _) = CreateStand();
        var action = new ActionId(1);
        engine.Actions.SetEffect(action, 1f);
        engine.SetInitialRelation(PerceiverId, FriendId, new SocialRelation(0.05f, 0f, 0f, 0f));

        engine.Perceive(PerceiverId, GameEvent.Occurred(ActorId, action, FriendId), 0f);

        // √(0.05·1.0) ≈ 0.2236 > 0.2 — пережито.
        FloatAssert.Approximately(0.2236f, engine.GetState(PerceiverId).Emotions[EmotionKind.HappyFor]);
    }

    [Fact]
    public void Causes_FortunesKinds_PointToPatient()
    {
        // Причина Fortunes — сам пациент (дополнение ADR-016): «о ком событие», а не «кто
        // виноват». Положительное событие (d_other=+0.8 при L=+0.6): HappyFor и сопутствующий
        // Joy; HappyFor адресован пациенту, Joy — агенту события.
        var (engine, _) = CreateStand();
        var action = new ActionId(1);
        engine.Actions.SetEffect(action, 0.8f);
        engine.SetInitialRelation(PerceiverId, FriendId, new SocialRelation(0.6f, 0f, 0f, 0f));
        engine.GetState(PerceiverId).Appraisal.SetMerit(FriendId, 0.6f);

        engine.Perceive(PerceiverId, GameEvent.Occurred(ActorId, action, FriendId), 0f);

        var state = engine.GetState(PerceiverId);
        Assert.True(state.Emotions[EmotionKind.HappyFor] > 0.9f);
        Assert.True(state.Emotions[EmotionKind.Joy] > 0.9f);
        Assert.Equal(FriendId, state.CauseOf(EmotionKind.HappyFor));
        Assert.Equal(ActorId, state.CauseOf(EmotionKind.Joy));
    }

    [Theory]
    [InlineData(GameEvent.NoAgent)]
    [InlineData(GameEvent.UnknownAgent)]
    public void Causes_SpecialAgents_FortunesStillPointToPatient(int agentId)
    {
        // NoAgent/UnknownAgent допускают Fortunes (пациент определён), и причина — пациент;
        // у небытийного агента причинно-следственная ветка просто отсутствует.
        var (engine, _) = CreateStand();
        var action = new ActionId(1);
        engine.Actions.SetEffect(action, -0.8f);
        engine.SetInitialRelation(PerceiverId, FriendId, new SocialRelation(0.6f, 0f, 0f, 0f));
        engine.GetState(PerceiverId).Appraisal.SetMerit(FriendId, 0.6f);

        engine.Perceive(PerceiverId, new GameEvent(agentId, action, FriendId, EventStatus.Occurred, 1f), 0f);

        var state = engine.GetState(PerceiverId);
        Assert.Equal(FriendId, state.CauseOf(EmotionKind.SorryFor));
        Assert.Null(state.CauseOf(EmotionKind.Distress));
    }

    [Fact]
    public void PerceiveRumor_ScalesOnceAndUsesListenerMerit()
    {
        // Слух: уверенность 0.75 × HopDecay 0.8 = 0.6 — масштаб применяется ровно один раз;
        // Deservingness считается из Merit СЛУШАТЕЛЯ (+0.7), а не рассказчика (−0.9):
        // SorryFor = √(0.7·0.8) × 0.6 = 0.448999. С Merit рассказчика было бы
        // √(0.9·0.8) × 0.6 = 0.509 (Schadenfreude) — тест различает эти случаи.
        var (engine, _) = CreateStand();
        var rob = new ActionId(1);
        engine.Actions.SetEffect(rob, -0.8f);
        engine.GetState(PerceiverId).Appraisal.SetMerit(StrangerId, 0.7f);
        engine.GetState(ActorId).Appraisal.SetMerit(StrangerId, -0.9f);

        var rumor = new KnowledgeItem(
            fromId: ActorId, toId: StrangerId,
            relationship: new ActionKnowledge(ActorId, rob.Value, StrangerId),
            certainty: 0.75f, sourceId: ActorId, time: 0f);
        Assert.True(engine.ReceiveRumor(ActorId, rumor, 0f));
        Assert.True(engine.RelayAndPerceive(ActorId, PerceiverId, rumor, 1f, out bool accepted, new RumorParameters()));
        Assert.True(accepted);

        var state = engine.GetState(PerceiverId);
        FloatAssert.Approximately(0.448999f, state.Emotions[EmotionKind.SorryFor]);
        FloatAssert.Approximately(0.448999f, state.Emotions[EmotionKind.Distress]);
        Assert.Equal(0f, state.Emotions[EmotionKind.Schadenfreude]);
        // Причина — пациент, о котором рассказали.
        Assert.Equal(StrangerId, state.CauseOf(EmotionKind.SorryFor));
    }

    [Fact]
    public void RemoveNpc_ClearsMeritsAndCausesAtRemaining()
    {
        var (engine, _) = CreateStand();
        var action = new ActionId(1);
        engine.Actions.SetEffect(action, -0.8f);
        engine.GetState(PerceiverId).Appraisal.SetMerit(FriendId, 0.7f);
        engine.SetInitialRelation(PerceiverId, FriendId, new SocialRelation(0f, 0f, 0f, 0f));
        engine.Perceive(PerceiverId, GameEvent.Occurred(ActorId, action, FriendId), 0f);
        Assert.Equal(FriendId, engine.GetState(PerceiverId).CauseOf(EmotionKind.SorryFor));

        Assert.True(engine.RemoveNpc(FriendId));

        var state = engine.GetState(PerceiverId);
        Assert.Equal(0f, state.Appraisal.GetMerit(FriendId));
        Assert.Null(state.CauseOf(EmotionKind.SorryFor));
    }

    [Fact]
    public void RemoveObject_ClearsMeritsAndAttractionCausesAtRemaining()
    {
        // Объект не участвует в Fortunes (не-NPC), но Merit к нему и причины Attraction
        // (PerceiveObject пишет cause = target) каскад обязан чистить одинаково.
        var (engine, graph) = CreateStand();
        int objectId = 100;
        graph.AddNode(new Node(objectId));
        engine.GetState(PerceiverId).Appraisal.SetMerit(objectId, 0.7f);
        engine.GetState(PerceiverId).Appraisal.SetAttitude(objectId, 0.8f);
        engine.PerceiveObject(PerceiverId, objectId, 0f);
        Assert.Equal(objectId, engine.GetState(PerceiverId).CauseOf(EmotionKind.Appreciation));

        Assert.True(engine.RemoveObject(objectId));

        var state = engine.GetState(PerceiverId);
        Assert.Equal(0f, state.Appraisal.GetMerit(objectId));
        Assert.Equal(0f, state.Appraisal.GetAttitude(objectId));
        Assert.Null(state.CauseOf(EmotionKind.Appreciation));
    }

    [Fact]
    public void RelationDelta_IgnoresFortunesComponents()
    {
        // 7A: дельта к агенту — только через Well-being/Attribution/Compounds. Эталон
        // полицейского (L=+0.3, effect=−0.9, Merit=0): SorryFor не добавляет ничего,
        // отношение 1→3 сдвигается ровно на Apply(Neutral, FromOwnEmotion(Distress=0.6)).
        var (engine, _) = CreateStand();
        var arrest = new ActionId(1);
        engine.Actions.SetEffect(arrest, -0.9f);
        engine.SetInitialRelation(PerceiverId, ActorId, SocialRelation.Neutral);
        engine.SetInitialRelation(PerceiverId, FriendId, new SocialRelation(0.3f, 0f, 0f, 0f));

        engine.Perceive(PerceiverId, GameEvent.Occurred(ActorId, arrest, FriendId), 0f);

        // SorryFor возник (0.51961524), но в дельту не входит.
        FloatAssert.Approximately(0.51961524f, engine.GetState(PerceiverId).Emotions[EmotionKind.SorryFor], 0.0000001f);
        var expected = SocialRelationRules.Apply(
            SocialRelation.Neutral,
            SocialRelationRules.FromOwnEmotion(EmotionVector.Zero.With(EmotionKind.Distress, 0.6f)));
        var actual = engine.GetCurrentRelation(PerceiverId, ActorId);
        Assert.NotNull(actual);
        Assert.Equal(expected.Liking, actual!.Liking, precision: 5);
        Assert.Equal(expected.Dominance, actual.Dominance, precision: 5);
    }

    [Fact]
    public void DesirabilitySource_DefaultAndCustom_PlumbingThroughEngine()
    {
        // Умолчание — stateless-синглтон; пользовательский источник применяется; null
        // отклоняется (политика Thresholds).
        var (engine, _) = CreateStand();
        Assert.Equal(EngineDesirabilitySource.Default, engine.DesirabilitySource);

        var custom = new ConstantDesirabilitySource();
        engine.DesirabilitySource = custom;
        Assert.Same(custom, engine.DesirabilitySource);

        Assert.Throws<ArgumentNullException>(() => engine.DesirabilitySource = null!);

        var action = new ActionId(1);
        engine.Actions.SetEffect(action, -0.8f);
        engine.Perceive(PerceiverId, GameEvent.Occurred(ActorId, action, FriendId), 0f);
        Assert.True(engine.GetState(PerceiverId).Emotions[EmotionKind.Joy] > 0.8f);
        Assert.Equal(0f, engine.GetState(PerceiverId).Emotions[EmotionKind.SorryFor]);
    }

    private sealed class ConstantDesirabilitySource : IDesirabilitySource
    {
        public DesirabilityAssessment Evaluate(in DesirabilityContext context) =>
            new(wellBeingPositive: 0.9f, 0f, 0f, 0f, 0f, hasFortunesOfOthers: false);
    }
}
