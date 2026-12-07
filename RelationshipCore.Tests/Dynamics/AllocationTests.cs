using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;
using RelationshipCore.Groups;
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

    [Fact]
    public void Perceive_WithS1HotPath_AllocatesWithinBudget()
    {
        // Подэтап S1 (ADR-020): горячий путь с несколькими косвенными Fortunes-кандидатами,
        // субъективной группой, MembershipBelief и агрегацией четырёх причин. Состав к
        // прежнему Perceive-замеру (~1008 Б): адаптер EngineIndirectBeliefSource (~48 Б) +
        // вызовы GetEdges (AsReadOnly ~48 Б за три обращения: кандидаты, когнитивная
        // единица, GetNodeEdge внутри) + стимул. Прогрев насыщает историю и словари.
        // Замерено локально: бюджет с ~2x запасом от фактического значения.
        const long S1PerceiveBudgetBytes = 1600;

        var engine = CreateS1Engine();
        var evt = new GameEvent(2, new ActionId(2), 3, EventStatus.Occurred, 1f);

        for (int i = 0; i < WarmupIterations; i++)
        {
            engine.Perceive(1, evt, time: 0f);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < MeasureIterations; i++)
        {
            engine.Perceive(1, evt, time: 0f);
        }

        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / MeasureIterations;
        Assert.True(
            perCall < S1PerceiveBudgetBytes,
            $"Perceive (S1: кандидаты + единица + MembershipBelief) аллоцирует {perCall} байт на вызов, " +
            $"что больше бюджета {S1PerceiveBudgetBytes}.");
    }

    [Fact]
    public void Perceive_WithS2RoleHotPath_AllocatesWithinBudget()
    {
        // Подэтап S2 (ADR-021): горячий путь с активными ролями агента, встроенной
        // RoleExpectationTable, ЯВНОЙ ActiveAgentRole и диагностической трассировкой
        // (перегрузка с out RoleModulationTrace — value-тип, без аллокаций). Выбор роли
        // и нормализация ожидаемости не создают объектов: lookup таблицы — словарный,
        // трассировка — стек. Замерено локально 1376 байт/вызов (прежний Perceive-путь
        // с записью знания очевидца и дельтой отношения + атрибуция при ненулевом praise);
        // бюджет с ~2x запасом от замера, по политике набора.
        const long S2PerceiveBudgetBytes = 2760;

        var engine = CreateS2RoleEngine();
        var evt = new GameEvent(2, new ActionId(2), 3, EventStatus.Occurred, 1f);
        var overrideWithRole = new EventAppraisalOverride(activeAgentRole: "police");

        for (int i = 0; i < WarmupIterations; i++)
        {
            engine.Perceive(1, evt, time: 0f, overrideWithRole, out _, out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < MeasureIterations; i++)
        {
            engine.Perceive(1, evt, time: 0f, overrideWithRole, out _, out _);
        }

        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / MeasureIterations;
        Assert.True(
            perCall < S2PerceiveBudgetBytes,
            $"Perceive (S2: роли + таблица ожиданий + явная роль + трассировка) аллоцирует {perCall} байт на вызов, " +
            $"что больше бюджета {S2PerceiveBudgetBytes}.");
    }

    // Движок S2: перцепиент 1, агент 2 с ролями «police» и «father» (явная — «police»),
    // пациент 3. Встроенная таблица ожиданий содержит обе роли; praise ненулевой.
    // MembershipBelief/косвенные кандидаты не подключены — изолируется только ролевой путь.
    private static SocialDynamicsEngine CreateS2RoleEngine()
    {
        const int Perceiver = 1, Agent = 2, Patient = 3;
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var praiseAction = new ActionId(2);
        actions.SetEffect(praiseAction, -0.6f);

        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { Perceiver, Agent, Patient })
        {
            graph.AddNode(new RelationshipCore.Nodes.Node(id));
            engine.RegisterNpc(id);
        }

        var agent = engine.GetState(Agent);
        agent.AddRole("police");
        agent.AddRole("father");
        engine.RoleExpectations.SetExpectedness("police", praiseAction, -0.8f);
        engine.RoleExpectations.SetExpectedness("father", praiseAction, -0.9f);
        engine.SetInitialRelation(Perceiver, Agent, new SocialRelation(0.6f, 0f, 0f, 0f));
        engine.GetState(Perceiver).Appraisal.SetPraise(praiseAction, -0.6f);
        return engine;
    }

    // Движок S1: перцепиент 1, агенты/кандидаты 2 и 4, пациент 3, группы 5 и 6.
    // У перцепиента: симпатии к обоим агентам, два косвенных убеждения об отношении
    // кандидатов к пациенту, объективное членство в группе 5, убеждение о членстве
    // агента 2 в группе 5, solidarity к группе и агенту, praise действия.
    private static SocialDynamicsEngine CreateS1Engine()
    {
        const int Perceiver = 1, FirstAgent = 2, Patient = 3, SecondAgent = 4, GroupA = 5, GroupB = 6;
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var praiseAction = new ActionId(2);
        actions.SetEffect(praiseAction, -0.6f);

        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { Perceiver, FirstAgent, Patient, SecondAgent, GroupA, GroupB })
        {
            graph.AddNode(new RelationshipCore.Nodes.Node(id));
            engine.RegisterNpc(id);
        }

        engine.SetInitialRelation(Perceiver, FirstAgent, new SocialRelation(0.6f, 0f, 0f, 0.3f));
        engine.SetInitialRelation(Perceiver, SecondAgent, new SocialRelation(-0.4f, 0f, 0f, 0f));
        var owner = graph.GetNode(Perceiver)!;
        graph.AddEdge(owner, new RelationshipCore.Edges.Edge(graph.GetNode(FirstAgent)!, graph.GetNode(Patient)!, new SocialRelation(0.7f, 0f, 0f, 0f)));
        graph.AddEdge(owner, new RelationshipCore.Edges.Edge(graph.GetNode(SecondAgent)!, graph.GetNode(Patient)!, new SocialRelation(-0.7f, 0f, 0f, 0f)));

        // Объективное членство + субъективное убеждение о членстве агента в группе:
        // активирует когнитивную единицу на каждом Perceive с praise.
        graph.AddDirectEdge(new RelationshipCore.Edges.Edge(owner, graph.GetNode(GroupA)!, MemberRelationship.Instance));
        Assert.True(engine.KnowMembership(Perceiver, FirstAgent, GroupA, isMember: true, 1f, Perceiver, 0f));
        Assert.True(engine.KnowMembership(Perceiver, SecondAgent, GroupB, isMember: false, 1f, Perceiver, 0f));

        engine.GetState(Perceiver).Appraisal.SetPraise(praiseAction, 0.7f);
        return engine;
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
