using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Dynamics;

/// <summary>
/// Бюджеты аллокаций горячего пути движка (E4-P2). Замер через
/// GC.GetAllocatedBytesForCurrentThread: прогрев 100 итераций (JIT + первичные словари),
/// замер на 1000 вызовах. Бюджеты зафиксированы с запасом ~2x от замера, чтобы не флапать
/// в CI, но ловить грубую регрессию аллокаций. Категория Performance — как у перф-тестов графа.
/// </summary>
[Trait("Category", "Performance")]
public class AllocationTests
{
    private const int Alice = 1;
    private const int Bob = 2;

    private static readonly ActionId Help = new(1);

    // Замерено локально ~720 байт/вызов (этап A, 24 эмоции). Состав: EngineAttitudeSource
    // (~48 Б), Builder стимула в ComputeStimulus (~24 Б объекта + 120 Б буфера float[24]),
    // буфер модуляции личностью в PersonalityRules.Modulate (120 Б), Builder составных в
    // EmotionRules.AddCompounds (~24 Б + 120 Б), буфер слияния в DecayRules.Merge (120 Б),
    // новый Edge при записи отношения (~40 Б) и мелочь. Рост от 10 эмоций (408 Б) — 1.8x,
    // ниже пропорционального 24/10 = 2.4x: три буфера выросли с 64 до 120 Б, плюс один
    // новый Builder из AddCompounds.
    private const long PerceiveBudgetBytes = 1440;

    // Замерено локально ~272 байт/вызов (этап A, 24 эмоции). Состав: буфер выраженных эмоций
    // в ExpressedEmotions (120 Б вместо 64 Б), новый Edge при записи отношения (~40 Б) и мелочь.
    private const long ObserveExpressionBudgetBytes = 544;

    private const int WarmupIterations = 100;
    private const int MeasureIterations = 1000;

    [Fact]
    public void Perceive_AllocatesWithinBudget()
    {
        var engine = CreateEngine();
        var evt = new GameEvent(Bob, Help, Alice, dc: 0.8f);

        for (int i = 0; i < WarmupIterations; i++)
        {
            engine.Perceive(Alice, evt, time: 0f);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < MeasureIterations; i++)
        {
            engine.Perceive(Alice, evt, time: 0f);
        }

        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / MeasureIterations;
        Assert.True(
            perCall < PerceiveBudgetBytes,
            $"Perceive аллоцирует {perCall} байт на вызов, что больше бюджета {PerceiveBudgetBytes}.");
    }

    [Fact]
    public void ObserveExpression_AllocatesWithinBudget()
    {
        var engine = CreateEngine();
        // Expresser должен что-то выражать: одно событие до замера.
        engine.Perceive(Bob, new GameEvent(Alice, Help, Bob, dc: 0.8f), time: 0f);

        for (int i = 0; i < WarmupIterations; i++)
        {
            engine.ObserveExpression(Alice, Bob, time: 0f);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < MeasureIterations; i++)
        {
            engine.ObserveExpression(Alice, Bob, time: 0f);
        }

        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / MeasureIterations;
        Assert.True(
            perCall < ObserveExpressionBudgetBytes,
            $"ObserveExpression аллоцирует {perCall} байт на вызов, что больше бюджета {ObserveExpressionBudgetBytes}.");
    }

    // Минимальный движок: два NPC с узлами графа, действие с положительным эффектом,
    // стартовое отношение Alice -> Bob.
    private static SocialDynamicsEngine CreateEngine()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Help, 0.6f);

        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(Alice);
        engine.RegisterNpc(Bob);
        graph.AddNode(new Node(Alice));
        graph.AddNode(new Node(Bob));
        engine.SetInitialRelation(Alice, Bob, new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0.2f, solidarity: 0f));

        return engine;
    }
}
