using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Покомпонентная причина эмоции (ADR-016): причина хранится по типам, обновляется только
/// для компонент, перебивших затухший остаток; конгруэнтность проверяет причину по типу.
/// </summary>
public class EmotionCauseTests
{
    private static readonly ActionId Harm = new(1);   // effect −0.8
    private static readonly ActionId Gift = new(2);   // effect +0.8

    private static (SocialDynamicsEngine Engine, DeepGraph Graph) CreateScenario()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Harm, -0.8f);
        actions.SetEffect(Gift, 0.8f);
        var engine = new SocialDynamicsEngine(graph, actions);
        for (int id = 1; id <= 3; id++)
        {
            engine.RegisterNpc(id);
            graph.AddNode(new Node(id));
            // Attitude к себе 0.9: distress/joy = avg(0.9, 0.8) = 0.85.
            engine.GetState(id).Appraisal.SetAttitude(id, 0.9f);
        }

        return (engine, graph);
    }

    [Fact]
    public void ObserveExpression_CongruenceCheckedPerEmotionType()
    {
        // Сценарий ADR-016: A (2) вызвал Distress, B (3) вызвал Joy у перцевера 1.
        // Конгруэнтность с A по Distress блокируется причиной A, а причина B у Joy
        // не блокирует конгруэнтность с B по Distress — одно поле на вектор давало бы
        // обратный результат в обоих случаях.
        var (engine, graph) = CreateScenario();
        engine.Perceive(1, GameEvent.Occurred(agentId: 2, Harm, patientId: 1), time: 0f);
        engine.Perceive(1, GameEvent.Occurred(agentId: 3, Gift, patientId: 1), time: 0f);
        Assert.Equal(2, engine.GetState(1).CauseOf(EmotionKind.Distress));
        Assert.Equal(3, engine.GetState(1).CauseOf(EmotionKind.Joy));

        // Оба выражающих переживают Distress (события без агента, их причины не важны).
        engine.Perceive(2, new GameEvent(GameEvent.NoAgent, Harm, 2, EventStatus.Occurred, 1f), time: 0f);
        engine.Perceive(3, new GameEvent(GameEvent.NoAgent, Harm, 3, EventStatus.Occurred, 1f), time: 0f);

        // Наблюдение A: Distress вызван самим A → положительной конгруэнтности нет,
        // liking (побочный эффект конгруэнтности) не растёт.
        float likingBeforeA = engine.GetCurrentRelation(1, 2)?.Liking ?? 0f;
        engine.ObserveExpression(1, 2, time: 0f);
        float likingAfterA = engine.GetCurrentRelation(1, 2)?.Liking ?? 0f;
        Assert.Equal(likingBeforeA, likingAfterA, precision: 5);

        // Наблюдение B: Distress вызван A, а не B → конгруэнтность по Distress разрешена
        // (причина Joy = B её не блокирует): liking растёт.
        float likingBeforeB = engine.GetCurrentRelation(1, 3)?.Liking ?? 0f;
        engine.ObserveExpression(1, 3, time: 0f);
        float likingAfterB = engine.GetCurrentRelation(1, 3)?.Liking ?? 0f;
        Assert.True(likingAfterB > likingBeforeB,
            $"Конгруэнтность по Distress с B должна была дать рост liking: {likingBeforeB} → {likingAfterB}.");
    }

    [Fact]
    public void Perceive_SubThresholdEvent_DoesNotOverwriteCause()
    {
        // Пункт G аудита (частный случай через гейт ADR-013): подпороговое значение после
        // гейта равно нулю, остатка не перебивает и причину не перезаписывает.
        var (engine, _) = CreateScenario();
        engine.Perceive(1, GameEvent.Occurred(agentId: 2, Harm, patientId: 1), time: 0f);
        Assert.Equal(2, engine.GetState(1).CauseOf(EmotionKind.Distress));

        // Потенциал = avg(0.9, 0.8) × certainty 0.2 = 0.17 < порога 0.2 — после гейта ноль.
        engine.Perceive(1, new GameEvent(3, Harm, 1, EventStatus.Occurred, certainty: 0.2f), time: 1f);

        Assert.Equal(2, engine.GetState(1).CauseOf(EmotionKind.Distress));
    }

    [Fact]
    public void Perceive_EventWeakerThanResidue_DoesNotOverwriteCause()
    {
        // Значение события выше порога, но слабее затухшего остатка: не перебивает,
        // причина остаётся прежней (правило «перебило остаток», ADR-016).
        var (engine, _) = CreateScenario();
        engine.Perceive(1, GameEvent.Occurred(agentId: 2, Harm, patientId: 1), time: 0f); // 0.85

        engine.Perceive(1, new GameEvent(3, Harm, 1, EventStatus.Occurred, certainty: 0.4f), time: 0f); // 0.34 > 0.2, но < 0.85

        Assert.True(engine.GetState(1).Emotions[EmotionKind.Distress] > 0.8f);
        Assert.Equal(2, engine.GetState(1).CauseOf(EmotionKind.Distress));
    }

    [Fact]
    public void Perceive_NoAgentOverwritesIdentifiedAgentCause_WithNull()
    {
        // Событие без агента (NoAgent) — отсутствие причины (null), а не служебное значение.
        var (engine, _) = CreateScenario();
        engine.Perceive(1, new GameEvent(2, Harm, 1, EventStatus.Occurred, certainty: 0.5f), time: 0f);
        Assert.Equal(2, engine.GetState(1).CauseOf(EmotionKind.Distress));

        // Более сильное событие без агента перебивает остаток и стирает причину в null.
        engine.Perceive(1, new GameEvent(GameEvent.NoAgent, Harm, 1, EventStatus.Occurred, 1f), time: 0f);

        Assert.Null(engine.GetState(1).CauseOf(EmotionKind.Distress));
    }

    [Fact]
    public void Perceive_UnknownAgent_CauseIsNull()
    {
        var (engine, _) = CreateScenario();

        engine.Perceive(1, new GameEvent(GameEvent.UnknownAgent, Harm, 1, EventStatus.Occurred, 1f), time: 0f);

        Assert.True(engine.GetState(1).Emotions[EmotionKind.Distress] > 0f);
        Assert.Null(engine.GetState(1).CauseOf(EmotionKind.Distress));
    }
}
