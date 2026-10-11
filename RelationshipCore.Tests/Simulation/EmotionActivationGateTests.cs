using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;
using RelationshipCore.Tests.Dynamics;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Гейт возникновения эмоции (ADR-013): потенциал становится переживанием только строго выше
/// порога активации; дельты отношений продолжают считаться от негейтованного потенциала.
/// </summary>
public class EmotionActivationGateTests
{
    private static readonly ActionId Nasty = new(1);

    // Событие с контролируемым потенциалом Distress у перцевера 1: effect = −p, attitude к себе
    // = p, certainty = 1 → intensity = avg(p, p) × 1 = p. Агент 2 идентифицирован.
    private static (SocialDynamicsEngine Engine, DeepGraph Graph, NpcState Perceiver) CreateScenario(float potential)
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Nasty, -potential);
        var engine = new SocialDynamicsEngine(graph, actions);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2));
        graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral, SocialRelation.Neutral);
        perceiver.Appraisal.SetAttitude(1, potential);
        return (engine, graph, perceiver);
    }

    [Fact]
    public void Perceive_SubThresholdPotential_EmotionNotExperienced_ButRelationShifts()
    {
        // Асимметрия ADR-013 (п. 2): потенциал 0.16 не переживается, но дельта отношения
        // от него применяется как прежде: 0.16 × gain 0.3 = 0.048 (демпфер при current=0 равен 1).
        var (engine, graph, perceiver) = CreateScenario(0.16f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, Nasty, patientId: 1), time: 0f);

        for (int i = 0; i < EmotionVector.Count; i++)
        {
            Assert.Equal(0f, perceiver.Emotions[(EmotionKind)i]);
        }

        var relation = (SocialRelation)graph.GetEdge<SocialRelation>(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
        FloatAssert.Approximately(-0.048f, relation.Dominance);
        FloatAssert.Approximately(-0.048f, relation.Liking);
    }

    [Fact]
    public void Perceive_PotentialEqualToThreshold_DoesNotProduceEmotion()
    {
        // Строгое сравнение (ADR-013, п. 3; OCC-2e гл. 9 «exceeds the threshold»): потенциал,
        // равный порогу, эмоцию не порождает.
        var (engine, _, perceiver) = CreateScenario(0.2f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, Nasty, patientId: 1), time: 0f);

        Assert.Equal(0f, perceiver.Emotions[EmotionKind.Distress]);
    }

    [Fact]
    public void Perceive_PotentialAboveThreshold_ProducesEmotion()
    {
        // Вычитание порога равно нулю (ADR-013, п. 6): эмоция возникает сразу с полным
        // потенциалом, а не с разности «потенциал − порог».
        var (engine, _, perceiver) = CreateScenario(0.24f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, Nasty, patientId: 1), time: 0f);

        FloatAssert.Approximately(0.24f, perceiver.Emotions[EmotionKind.Distress]);
    }

    [Fact]
    public void Perceive_SubThresholdPotential_NotExpressedNotVisible()
    {
        // Невозникшая эмоция не выражается и не отображается: состояние пусто, гейтовать нечего.
        var (engine, _, perceiver) = CreateScenario(0.16f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, Nasty, patientId: 1), time: 0f);

        Assert.Equal(EmotionVector.Zero, engine.VisibleEmotions(1, time: 0f));
        Assert.Equal(EmotionVector.Zero, perceiver.ExpressedEmotions(engine.Thresholds));
    }

    [Fact]
    public void Perceive_DecayedBelowThreshold_StaysInState_ButHiddenFromDisplay()
    {
        // Затухшие остатки не перегейчиваются (ADR-013, п. 5): накопленная эмоция, опустившаяся
        // ниже порога при затухании, остаётся в состоянии; от глаз её прячет фильтр отображения.
        var (engine, _, perceiver) = CreateScenario(0.9f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, Nasty, patientId: 1), time: 0f);
        engine.AdvanceTo(20f); // 0.9 × e^(−0.1×20) ≈ 0.122 < 0.2

        float residue = perceiver.Emotions[EmotionKind.Distress];
        FloatAssert.Approximately(0.9f * MathF.Exp(-2f), residue, tolerance: 0.01f);
        Assert.True(residue is > 0f and < 0.2f);
        Assert.Equal(0f, engine.VisibleEmotions(1, time: 20f)[EmotionKind.Distress]);
    }

    [Fact]
    public void Perceive_OutParameter_ReturnsUngatedPotential()
    {
        // ADR-013, «Последствия»: потенциал перехватываем вызывающей стороной без повторного
        // вычисления — гейт его не обнуляет для вызывающего (задел под этап D, FEAR-POTENTIAL).
        var (engine, _, perceiver) = CreateScenario(0.16f);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, Nasty, patientId: 1), time: 0f, out var potential);

        FloatAssert.Approximately(0.16f, potential[EmotionKind.Distress]);
        Assert.Equal(0f, perceiver.Emotions[EmotionKind.Distress]);
    }
}
