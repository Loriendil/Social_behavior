using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Dynamics;

/// <summary>
/// Бюджеты аллокаций горячего пути движка (E4-P2). Замер через
/// GC.GetAllocatedBytesForCurrentThread: прогрев <see cref="WarmupIterations"/> итераций
/// (JIT + первичные словари + насыщение кольцевых буферов истории рёбер, см. ниже),
/// замер на <see cref="MeasureIterations"/> вызовах. Бюджеты зафиксированы с запасом ~2x
/// от замера, чтобы не флапать в CI, но ловить грубую регрессию аллокаций.
/// Категория Performance — как у перф-тестов графа.
/// </summary>
[Trait("Category", "Performance")]
public class AllocationTests
{
    private const int Alice = 1;
    private const int Bob = 2;

    private static readonly ActionId Help = new(1);

    // Замерено локально ~720 байт/вызов (этап A, 24 эмоции); ~1008 после R6-A1 (запись знания
    // очевидца на каждый Perceive) и включения истории (замер в установившемся режиме: буфер
    // истории насыщен на прогреве и не растёт, удерживаются ссылки на уже созданные
    // SocialRelation — меняется удержание, не аллокация). Состав: EngineAttitudeSource
    // (~48 Б), Builder стимула в ComputeStimulus (~24 Б объекта + 120 Б буфера float[24]),
    // буфер модуляции личностью в PersonalityRules.Modulate (120 Б), Builder составных в
    // EmotionRules.AddCompounds (~24 Б + 120 Б), буфер слияния в DecayRules.Merge (120 Б),
    // новый Edge при записи отношения (~40 Б) и мелочь. Рост от 10 эмоций (408 Б) — 1.8x,
    // ниже пропорционального 24/10 = 2.4x: три буфера выросли с 64 до 120 Б, плюс один
    // новый Builder из AddCompounds.
    private const long PerceiveBudgetBytes = 1440;

    // Замерено локально ~272 байт/вызов (этап A, 24 эмоции); ~312 после включения истории
    // (установившийся режим). Состав: буфер выраженных эмоций
    // в ExpressedEmotions (120 Б вместо 64 Б), новый Edge при записи отношения (~40 Б) и мелочь.
    private const long ObserveExpressionBudgetBytes = 544;

    // Прогрев до установившегося режима: кольцевой буфер истории ребра Alice -> Bob
    // (MaxHistory = 1024, рост удвоением от 4) должен перестать расти ДО замера, иначе конкретный
    // вызов с удвоением буфера вылетел бы за бюджет не из-за регрессии, а из-за амортизированного
    // роста истории. 1100 > 1024 гарантирует насыщение буфера на прогреве.
    private const int WarmupIterations = 1100;
    private const int MeasureIterations = 1000;

    // Суммарный бюджет на прогон из 128 восприятий «с нуля» (все удвоения буфера истории
    // попадают в замер). Защита от неамортизированного роста истории: помимо per-call бюджета
    // в установившемся режиме ограничиваем и совокупную аллокацию разогрева.
    // Замерено ~133 КБ (≈1042 Б/вызов с учётом роста буфера и записи знания очевидца R6-A1),
    // бюджет с запасом ~2x.
    private const int TotalRunPerceives = 128;
    private const long TotalRunBudgetBytes = 280_000;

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

    [Fact]
    public void Perceive_TotalRun_AllocatesWithinBudget()
    {
        var engine = CreateEngine();
        var evt = new GameEvent(Bob, Help, Alice, dc: 0.8f);

        // Прогон «с нуля» без прогрева: все удвоения кольцевого буфера истории
        // (4 -> 8 -> ... -> 256 за 128 записей) попадают в замер целиком.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < TotalRunPerceives; i++)
        {
            engine.Perceive(Alice, evt, time: 0f);
        }

        long total = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(
            total < TotalRunBudgetBytes,
            $"128 вызовов Perceive аллоцируют {total} байт суммарно, что больше бюджета {TotalRunBudgetBytes}.");
    }

    [Fact]
    public void FromOwnEmotion_WithAnger_DoesNotAllocateExcessively()
    {
        // C9 аудита: ветка Anger > 0 в FromOwnEmotion не должна создавать массивы на вызов —
        // подмена конфликтной пары делается арифметически, без массивов и LINQ.
        var emotions = EmotionRules.AddCompounds(EmotionVector.Zero
            .With(EmotionKind.Reproach, 0.8f)
            .With(EmotionKind.Distress, 0.85f));

        SocialRelationRules.FromOwnEmotion(emotions); // прогрев JIT

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            SocialRelationRules.FromOwnEmotion(emotions);
        }
        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / 100;

        // Откаченная версия с двумя массивами даёт 64 байта/вызов; бюджет 32 ловит её,
        // а исправленная арифметическая версия не аллоцирует ничего.
        Assert.True(perCall < 32L, $"FromOwnEmotion с Anger аллоцирует {perCall} байт/вызов, ожидалось < 32 (без массивов и LINQ).");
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
