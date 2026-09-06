using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Жизненный цикл производных рёбер SocialRelation (TASK_edge_lifecycle_core_rev4.md):
/// ребро как следствие вычисления создаётся только при непустом результате вычисления (Д1а),
/// а при создании получает нейтральное начальное состояние в нулевой позиции истории (Д1б).
/// Отдельные стражи границы с авторской записью: SetInitialRelation создаёт ребро с любыми
/// значениями, включая нейтральные, и ровно с одной записью в истории.
/// </summary>
public class DerivedRelationWriteTests
{
    private const int Alice = 1;
    private const int Bob = 2;
    private const int Carol = 3;
    private const int Dave = 4;

    private static readonly ActionId Help = new(1);
    private static readonly ActionId Harm = new(2);

    private static SocialDynamicsEngine CreateEngine(out DeepGraph graph, params int[] npcIds)
    {
        graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Help, 0.6f);
        actions.SetEffect(Harm, -0.8f);

        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in npcIds)
        {
            engine.RegisterNpc(id);
            graph.AddNode(new Node(id));
        }

        return engine;
    }

    private static HistoryEdge? SocialHistoryEdge(DeepGraph graph, int fromId, int toId) =>
        graph.GetEdge<SocialRelation>(graph.GetNode(fromId)!, graph.GetNode(toId)!) as HistoryEdge;

    // ===== Производные записи: пустой результат (Д1а) =====

    [Fact]
    public void Perceive_WithoutEmotions_DoesNotCreateRelationEdge()
    {
        // Проверка 1: у Carol нулевые attitude и praise, обе ветки оценки молчат, эмоций нет —
        // рёбра к виновникам событий возникать не должны.
        var engine = CreateEngine(out var graph, Alice, Bob, Carol);

        engine.Perceive(Carol, GameEvent.Occurred(Alice, Harm, Bob), time: 0f);
        engine.Perceive(Carol, GameEvent.Occurred(Bob, Harm, Alice), time: 1f);

        Assert.Null(engine.GetCurrentRelation(Carol, Alice));
        Assert.Null(engine.GetCurrentRelation(Carol, Bob));
        Assert.Null(SocialHistoryEdge(graph, Carol, Alice));
        Assert.Null(SocialHistoryEdge(graph, Carol, Bob));
    }

    [Fact]
    public void Perceive_WithoutEmotions_StillRecordsKnowledgeEdges()
    {
        // Проверка 2: знание о событии хранится отдельными рёбрами ActionKnowledge
        // и не зависит от того, возникло ли ребро отношения.
        var engine = CreateEngine(out var graph, Alice, Bob, Carol);

        engine.Perceive(Carol, GameEvent.Occurred(Alice, Harm, Bob), time: 0f);
        engine.Perceive(Carol, GameEvent.Occurred(Bob, Harm, Alice), time: 1f);

        var carol = graph.GetNode(Carol)!;
        Assert.NotNull(graph.GetNodeEdge<ActionKnowledge>(carol, graph.GetNode(Alice)!, graph.GetNode(Bob)!));
        Assert.NotNull(graph.GetNodeEdge<ActionKnowledge>(carol, graph.GetNode(Bob)!, graph.GetNode(Alice)!));
    }

    [Fact]
    public void ObserveExpression_ZeroResult_DoesNotCreateRelationEdge()
    {
        // Проверка 3: второй производный путь. Ни у наблюдателя, ни у выражающего эмоций нет —
        // дельта нулевая, ребро не создаётся.
        var engine = CreateEngine(out var graph, Alice, Bob);

        engine.ObserveExpression(Alice, Bob, time: 0f);

        Assert.Null(engine.GetCurrentRelation(Alice, Bob));
        Assert.Null(SocialHistoryEdge(graph, Alice, Bob));
    }

    [Fact]
    public void TransferInformation_ZeroConfidentiality_DoesNotCreateRelationEdge()
    {
        // Проверка 4: третий производный путь минует UpdateRelation. confidentiality = 0 даёт
        // нулевой прирост familiarity: FamiliarityFromInformationTransfer(Neutral, 0) == Neutral.
        var engine = CreateEngine(out var graph, Alice, Bob);

        engine.TransferInformation(speakerId: Bob, listenerId: Alice, confidentiality: 0f, time: 0f);

        Assert.Null(engine.GetCurrentRelation(Alice, Bob));
        Assert.Null(SocialHistoryEdge(graph, Alice, Bob));
    }

    // ===== Производные записи: начальное состояние (Д1б) =====

    [Fact]
    public void Perceive_WithEmotion_CreatesEdgeWithNeutralAtHistoryStart()
    {
        // Проверки 5 и 5а: вычисление дало результат — ребро создаётся, и нулевой позицией
        // его истории является нейтральное отношение, от которого вычисление стартовало.
        var engine = CreateEngine(out var graph, Alice, Bob);
        engine.GetState(Alice).Appraisal.SetAttitude(Alice, 0.9f);

        engine.Perceive(Alice, new GameEvent(Bob, Help, Alice, dc: 0.8f), time: 0f);

        var edge = SocialHistoryEdge(graph, Alice, Bob);
        Assert.NotNull(edge);
        Assert.Equal(2, edge!.Count);
        Assert.Equal(SocialRelation.Neutral, (SocialRelation)edge.History[0]);

        var initial = engine.GetInitialRelation(Alice, Bob);
        var current = engine.GetCurrentRelation(Alice, Bob);
        Assert.Equal(SocialRelation.Neutral, initial);
        Assert.NotNull(current);
        Assert.Equal(current, (SocialRelation)edge.History[^1]);
        Assert.False(initial!.Equals(current)); // начальное и текущее различаются
    }

    [Fact]
    public void ObserveExpression_NonZeroResult_CreatesEdgeWithNeutralAtHistoryStart()
    {
        // Проверка 5б: второй путь. Bob выражает fear выше порога активации —
        // FromObservedExpression даёт ненулевую дельту dominance.
        var engine = CreateEngine(out var graph, Alice, Bob);
        var builder = new EmotionVector.Builder();
        builder.Set(EmotionKind.Fear, 0.5f);
        engine.GetState(Bob).Emotions = builder.Build();

        engine.ObserveExpression(Alice, Bob, time: 0f);

        var edge = SocialHistoryEdge(graph, Alice, Bob);
        Assert.NotNull(edge);
        Assert.Equal(2, edge!.Count);
        Assert.Equal(SocialRelation.Neutral, (SocialRelation)edge.History[0]);
        Assert.False(((SocialRelation)edge.History[^1]).Equals(SocialRelation.Neutral));
        Assert.Equal(SocialRelation.Neutral, engine.GetInitialRelation(Alice, Bob));
    }

    [Fact]
    public void TransferInformation_NonZeroGrowth_CreatesEdgeWithNeutralAtHistoryStart()
    {
        // Проверка 5б: третий путь. Ненулевая confidentiality поднимает familiarity —
        // ребро создаётся с нейтралью в нулевой позиции истории.
        var engine = CreateEngine(out var graph, Alice, Bob);

        engine.TransferInformation(speakerId: Bob, listenerId: Alice, confidentiality: 0.8f, time: 0f);

        var edge = SocialHistoryEdge(graph, Alice, Bob);
        Assert.NotNull(edge);
        Assert.Equal(2, edge!.Count);
        Assert.Equal(SocialRelation.Neutral, (SocialRelation)edge.History[0]);
        Assert.Equal(SocialRelation.Neutral, engine.GetInitialRelation(Alice, Bob));
        Assert.True(engine.GetCurrentRelation(Alice, Bob)!.Familiarity > 0f);
    }

    [Fact]
    public void SecondUpdate_DoesNotPrependNeutralAgain()
    {
        // Проверка 5в: нейтраль подставляется только при создании ребра. Два события,
        // изменивших отношение, дают историю длины 3 (нейтраль + два обновления), а не 4.
        var engine = CreateEngine(out var graph, Alice, Bob);
        engine.GetState(Alice).Appraisal.SetAttitude(Alice, 0.9f);

        engine.Perceive(Alice, new GameEvent(Bob, Help, Alice, dc: 0.8f), time: 0f);
        engine.Perceive(Alice, new GameEvent(Bob, Help, Alice, dc: 0.8f), time: 1f);

        var edge = SocialHistoryEdge(graph, Alice, Bob);
        Assert.NotNull(edge);
        Assert.Equal(3, edge!.Count);
        Assert.Equal(SocialRelation.Neutral, (SocialRelation)edge.History[0]);
    }

    [Fact]
    public void SetInitialRelation_GivesHistoryOfLengthOne()
    {
        // Проверка 5г (страж границы): авторское значение и есть начальное,
        // нейтраль перед ним не подставляется.
        var engine = CreateEngine(out var graph, Alice, Bob);
        var initial = new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0.2f, solidarity: 0f);

        engine.SetInitialRelation(Alice, Bob, initial);

        var edge = SocialHistoryEdge(graph, Alice, Bob);
        Assert.NotNull(edge);
        Assert.Equal(1, edge!.Count);
        Assert.Equal(initial, (SocialRelation)edge.History[0]);
    }

    [Fact]
    public void Num15_Reproduction_RumorBornEdge_HasNeutralInitialState()
    {
        // Проверка 5д (воспроизведение Num_15, данные встроены): у Dave рёбер к Alice и Bob
        // не было; приём слуха о действиях создаёт их законно (вычисление дало результат),
        // но с нейтралью в нулевой позиции — таблица начальных отношений показала бы нули.
        var engine = CreateEngine(out var graph, Alice, Bob, Carol, Dave);
        engine.SetInitialRelation(Carol, Dave, new SocialRelation(0.2f, 0f, 0.05f, 0f));
        engine.SetInitialRelation(Dave, Carol, new SocialRelation(0.2f, 0f, 0.05f, 0f));
        engine.GetState(Dave).Appraisal.SetAttitude(Dave, -0.2f);
        engine.GetState(Dave).Appraisal.SetPraise(Harm, -0.2f);

        var rumor1 = new KnowledgeItem(Alice, Bob, new ActionKnowledge(Alice, Harm.Value, Bob),
            certainty: 1f, sourceId: Carol, time: 0f);
        var rumor2 = new KnowledgeItem(Bob, Alice, new ActionKnowledge(Bob, Harm.Value, Alice),
            certainty: 1f, sourceId: Carol, time: 1f);

        Assert.True(engine.PerceiveRumor(Dave, rumor1, time: 0f));
        Assert.True(engine.PerceiveRumor(Dave, rumor2, time: 1f));

        foreach (var target in new[] { Alice, Bob })
        {
            var edge = SocialHistoryEdge(graph, Dave, target);
            Assert.NotNull(edge);
            Assert.Equal(2, edge!.Count);
            Assert.Equal(SocialRelation.Neutral, (SocialRelation)edge.History[0]);
            Assert.Equal(SocialRelation.Neutral, engine.GetInitialRelation(Dave, target));
            Assert.False(SocialRelation.Neutral.Equals(engine.GetCurrentRelation(Dave, target)));
        }
    }

    [Fact]
    public void ExistingEdge_ZeroResult_StillAppendsHistoryRecord()
    {
        // Проверка 6: защита касается только создания ребра. Существующее ребро при нулевом
        // результате обновляется как прежде — повторное подтверждение неизменного состояния
        // тоже событие в жизни отношения.
        var engine = CreateEngine(out var graph, Alice, Bob, Carol);
        engine.SetInitialRelation(Carol, Alice, SocialRelation.Neutral);

        // Эмоций нет (attitude и praise у Carol нулевые), дельта нулевая, результат — нейтраль.
        engine.Perceive(Carol, GameEvent.Occurred(Alice, Harm, Bob), time: 0f);

        var edge = SocialHistoryEdge(graph, Carol, Alice);
        Assert.NotNull(edge);
        Assert.Equal(2, edge!.Count);
        Assert.Equal(SocialRelation.Neutral, engine.GetCurrentRelation(Carol, Alice));
    }

    [Fact]
    public void SetInitialRelation_NeutralRelation_CreatesEdge()
    {
        // Проверка 7 (страж границы): авторское нейтральное ребро — поставленный флажок
        // «отношение есть, отношусь нейтрально» (ADR-012) — создаваться обязано.
        var engine = CreateEngine(out var graph, Alice, Bob);

        engine.SetInitialRelation(Alice, Bob, SocialRelation.Neutral);

        var edge = SocialHistoryEdge(graph, Alice, Bob);
        Assert.NotNull(edge);
        Assert.Equal(1, edge!.Count);
        Assert.Equal(SocialRelation.Neutral, engine.GetCurrentRelation(Alice, Bob));
    }

    [Fact]
    public void SolidarityOnlyNegativeDelta_AtZeroSolidarity_DoesNotCreateEdge()
    {
        // Проверка 8: Disappointment — единственная эмоция, входящая только в набор
        // -solidarity (EmotionValence). Дельта ненулевая, но ApplyBoundedUnit отсекает
        // solidarity снизу по нулю — результат равен нейтральному, и ребро не создаётся.
        var engine = CreateEngine(out var graph, Alice, Bob);
        engine.GetState(Alice).Appraisal.SetAttitude(Alice, 0.9f);

        // Опровержение ожидавшегося желательного события (effect > 0, attitude > 0).
        engine.Perceive(Alice, GameEvent.Disconfirmed(Bob, Help, Alice), time: 0f);

        // Предусловие: дельта действительно была ненулевой (эмоция сработала).
        Assert.True(engine.GetState(Alice).Emotions[EmotionKind.Disappointment] > 0f);
        Assert.Null(engine.GetCurrentRelation(Alice, Bob));
        Assert.Null(SocialHistoryEdge(graph, Alice, Bob));
    }

    [Fact]
    public void Num11_Reproduction_PerceiverWithZeroAppraisals_NoNewRelationEdges()
    {
        // Проверка 9 (воспроизведение Num_11, данные встроены): Carol воспринимает два события
        // с нулевыми оценками — после прогона рёбер Carol→Alice и Carol→Bob в графе нет,
        // а знание о событиях сохранено рёбрами ActionKnowledge.
        var engine = CreateEngine(out var graph, Alice, Bob, Carol, Dave);
        engine.SetInitialRelation(Alice, Bob, new SocialRelation(0.9f, 0.6f, 1f, 0.15f));
        engine.SetInitialRelation(Bob, Alice, new SocialRelation(0.9f, -0.2f, 1f, 0.15f));
        engine.SetInitialRelation(Carol, Dave, SocialRelation.Neutral);
        engine.SetInitialRelation(Dave, Carol, SocialRelation.Neutral);
        engine.GetState(Alice).Appraisal.SetAttitude(Alice, -0.3f);
        engine.GetState(Bob).Appraisal.SetAttitude(Bob, 0.9f);
        engine.GetState(Bob).Appraisal.SetPraise(Harm, 1f);
        engine.GetState(Carol).Appraisal.SetPraise(Harm, 0f);
        engine.GetState(Dave).Appraisal.SetPraise(Harm, 0f);

        engine.Perceive(Carol, GameEvent.Occurred(Alice, Harm, Bob), time: 0f);
        engine.Perceive(Carol, GameEvent.Occurred(Bob, Harm, Alice), time: 1f);

        Assert.Null(engine.GetCurrentRelation(Carol, Alice));
        Assert.Null(engine.GetCurrentRelation(Carol, Bob));

        // Знание о событиях не потеряно.
        var carol = graph.GetNode(Carol)!;
        Assert.NotNull(graph.GetNodeEdge<ActionKnowledge>(carol, graph.GetNode(Alice)!, graph.GetNode(Bob)!));
        Assert.NotNull(graph.GetNodeEdge<ActionKnowledge>(carol, graph.GetNode(Bob)!, graph.GetNode(Alice)!));

        // Существовавшее нейтральное ребро Carol→Dave не тронуто.
        var untouched = SocialHistoryEdge(graph, Carol, Dave);
        Assert.NotNull(untouched);
        Assert.Equal(1, untouched!.Count);
    }
}
