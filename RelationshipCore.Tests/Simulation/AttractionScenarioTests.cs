using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Эталонные сценарии B-1/B-2 этапа Attraction (TASK_stageB_core_attraction_rev1.md, §5):
/// встреча/фокус на сущности порождает моментальное liking с потенциалом |appealingness|;
/// события эту ветвь не запускают; отношения, знания, личность и составные не участвуют.
/// Числа — из формул проекта: потенциал = |attitude| (ADR-018 [П]), затухание e^(-0.1·dt),
/// порог возникновения 0.2 со строгим сравнением (ADR-013), дельты Liking —
/// FromOwnEmotion → Apply с демпфером (рис. 4 и IV-A-4 Ochs).
/// </summary>
public class AttractionScenarioTests
{
    private static readonly ActionId Betray = new(1);
    private static readonly ActionId Help = new(2);
    private static readonly ActionId Destroy = new(9);

    private static SocialRelation L(float liking) => new(liking, 0f, 0f, 0f);

    /// <summary>
    /// Стенд B-1: NPC 1–5; Liking(1→2)=+0.50, Liking(1→3)=−0.60, узел 4 без ребра,
    /// Liking(1→5)=+0.15; self-attitude NPC 1 = +0.90. Действия: Betray(effect −1) и
    /// Help(effect +0.6).
    /// </summary>
    private static (SocialDynamicsEngine Engine, DeepGraph Graph) CreateStand(Personality perceiver1 = default)
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Betray, -1f);
        actions.SetEffect(Help, 0.6f);
        var engine = new SocialDynamicsEngine(graph, actions);

        engine.RegisterNpc(1, perceiver1);
        foreach (var id in new[] { 2, 3, 4, 5 })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        graph.AddNode(new Node(1));
        engine.SetInitialRelation(1, 2, L(0.50f));
        engine.SetInitialRelation(1, 3, L(-0.60f));
        engine.SetInitialRelation(1, 5, L(0.15f));
        // NPC 4 — узел без ребра (ADR-011: отсутствие отношения — содержательное состояние).
        engine.GetState(1).Appraisal.SetAttitude(1, 0.90f);

        return (engine, graph);
    }

    /// <summary>
    /// Стенд B-2: единственный NPC 1 и не-NPC узлы 100–103 с attitude +0.80/−0.65/0.00/+0.20
    /// из Appraisal. Действие Destroy(effect −0.8); NPC 2 — агент события разрушения.
    /// </summary>
    private static (SocialDynamicsEngine Engine, DeepGraph Graph) CreateObjectStand(Personality perceiver1 = default)
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(Destroy, -0.8f);
        var engine = new SocialDynamicsEngine(graph, actions);

        graph.AddNode(new Node(1));
        var perceiver = engine.RegisterNpc(1, perceiver1);
        graph.AddNode(new Node(2));
        engine.RegisterNpc(2);
        foreach (var id in new[] { 100, 101, 102, 103 })
        {
            graph.AddNode(new Node(id));
        }

        perceiver.Appraisal.SetAttitude(100, 0.80f);
        perceiver.Appraisal.SetAttitude(101, -0.65f);
        perceiver.Appraisal.SetAttitude(102, 0.00f);
        perceiver.Appraisal.SetAttitude(103, 0.20f);
        return (engine, graph);
    }

    [Fact]
    public void PerceiveObject_PositiveLiking_AffectionWithoutRelationOrKnowledgeChanges()
    {
        // B-1: встреча с тем, кто нравится (Liking = +0.50), даёт Affection = |Liking|;
        // моментальная эмоция не меняет диспозицию (антиспираль, OCC-2e, гл. 8, с. 193) и не
        // создаёт знаний: встреча — не событие «кто-то что-то сделал».
        var (engine, _) = CreateStand();

        engine.PerceiveObject(1, 2, 0f, out var potential);

        Assert.Equal(0.50f, potential[EmotionKind.Affection], precision: 4);
        var state = engine.GetState(1);
        Assert.Equal(0.50f, state.Emotions[EmotionKind.Affection], precision: 4);
        Assert.Equal(0f, state.Emotions[EmotionKind.Appreciation]);
        Assert.Equal(2, state.CauseOf(EmotionKind.Affection));

        var relation = engine.GetCurrentRelation(1, 2);
        Assert.NotNull(relation);
        Assert.Equal(0.50f, relation!.Liking, precision: 4);
        Assert.Equal(0f, relation.Dominance, precision: 4);
        Assert.Equal(0f, relation.Solidarity, precision: 4);
        Assert.Empty(engine.RumorsOf(1));
    }

    [Fact]
    public void PerceiveObject_RepeatedEncounters_AffectionStableLikingUnchanged()
    {
        // B-1: повторные встречи не накручивают ни эмоцию (Merge берёт максимум), ни
        // отношение — «антиспираль»: ветвь Attraction не имеет обратной связи в Liking.
        var (engine, _) = CreateStand();

        engine.PerceiveObject(1, 2, 0f);
        engine.PerceiveObject(1, 2, 1f);

        Assert.Equal(0.50f, engine.GetState(1).Emotions[EmotionKind.Affection], precision: 4);
        Assert.Equal(0.50f, engine.GetCurrentRelation(1, 2)!.Liking, precision: 4);
    }

    [Fact]
    public void PerceiveObject_NegativeLiking_EnmityWithAffectionDecay()
    {
        // B-1: встреча с неприятным (Liking = −0.60) даёт Enmity = 0.6000; прежний Affection
        // за один такт затух до 0.5·e^(-0.1) ≈ 0.4524.
        var (engine, _) = CreateStand();
        engine.PerceiveObject(1, 2, 0f);

        engine.PerceiveObject(1, 3, 1f);

        var state = engine.GetState(1);
        Assert.Equal(0.60f, state.Emotions[EmotionKind.Enmity], precision: 4);
        Assert.Equal(0f, state.Emotions[EmotionKind.Distaste]);
        Assert.Equal(3, state.CauseOf(EmotionKind.Enmity));
        Assert.Equal(0.5f * MathF.Exp(-0.1f), state.Emotions[EmotionKind.Affection], precision: 4);
    }

    [Fact]
    public void PerceiveObject_NoRelationToTarget_ZeroPotentialAndNoEdgeCreated()
    {
        // B-1: узел 4 без ребра — нулевая appealingness, нулевой потенциал; встреча не создаёт
        // ни ребра (ADR-011: «не знакомы» остаётся «не знакомы»), ни записей знаний.
        var (engine, _) = CreateStand();

        engine.PerceiveObject(1, 4, 2f, out var potential);

        Assert.Equal(EmotionVector.Zero, potential);
        Assert.Null(engine.GetCurrentRelation(1, 4));
        Assert.Empty(engine.RumorsOf(1));
    }

    [Fact]
    public void PerceiveObject_SubThresholdLiking_PotentialWithoutExperience()
    {
        // B-1: Liking = +0.15 → потенциал 0.1500 есть, переживания нет (гейт со строгим >,
        // ADR-013); подпороговая встреча остаток не перебивает и причину не перезаписывает
        // (ADR-016) — состояние содержит только затухший остаток первой встречи.
        var (engine, _) = CreateStand();
        engine.PerceiveObject(1, 2, 0f);

        engine.PerceiveObject(1, 5, 2f, out var potential);

        Assert.Equal(0.15f, potential[EmotionKind.Affection], precision: 4);
        var state = engine.GetState(1);
        Assert.Equal(0.5f * MathF.Exp(-0.2f), state.Emotions[EmotionKind.Affection], precision: 4);
        Assert.Equal(2, state.CauseOf(EmotionKind.Affection));
    }

    [Fact]
    public void PerceiveObject_AfterBetrayals_EnmityFollowsCurrentLiking()
    {
        // B-1: два предательства ⟨2, Betray, 1⟩ (t=3, t=4) НЕ запускают Attraction — события
        // и объекты живут раздельно; Liking(1→2) падает по формулам Ochs:
        // +0.5000 → +0.0863 → −0.4933. Встреча после предательств даёт Enmity = |Liking|.
        var (engine, _) = CreateStand();
        engine.GetState(1).Appraisal.SetPraise(Betray, -1f);
        engine.PerceiveObject(1, 2, 0f);
        engine.PerceiveObject(1, 3, 1f);
        engine.PerceiveObject(1, 5, 2f);

        engine.Perceive(1, GameEvent.Occurred(2, Betray, 1), 3f);

        var afterFirstBetrayal = engine.GetState(1);
        Assert.Equal(0.95f, afterFirstBetrayal.Emotions[EmotionKind.Distress], precision: 4);
        Assert.Equal(1.0f, afterFirstBetrayal.Emotions[EmotionKind.Reproach], precision: 4);
        // Attraction событием не запускался: Enmity продолжил чистое затухание (0.6·e^(-0.2)),
        // новых компонент Attraction нет.
        Assert.Equal(0.6f * MathF.Exp(-0.2f), afterFirstBetrayal.Emotions[EmotionKind.Enmity], precision: 4);
        Assert.Equal(0f, afterFirstBetrayal.Emotions[EmotionKind.Appreciation]);
        Assert.Equal(0f, afterFirstBetrayal.Emotions[EmotionKind.Distaste]);
        Assert.Equal(0.0863f, engine.GetCurrentRelation(1, 2)!.Liking, precision: 4);

        engine.Perceive(1, GameEvent.Occurred(2, Betray, 1), 4f);
        Assert.Equal(-0.4933f, engine.GetCurrentRelation(1, 2)!.Liking, precision: 4);

        // К моменту t=25 прежние компоненты Attraction затухли: Enmity (от t=1) — 0.6·e^(-2.4),
        // Affection (от t=0) — 0.5·e^(-2.5).
        engine.AdvanceTo(25f);
        var decayed = engine.GetState(1);
        Assert.Equal(0.6f * MathF.Exp(-2.4f), decayed.Emotions[EmotionKind.Enmity], precision: 4);
        Assert.Equal(0.5f * MathF.Exp(-2.5f), decayed.Emotions[EmotionKind.Affection], precision: 4);

        // Встреча с предателем: appealingness = живой Liking = −0.4933 → Enmity = 0.4933.
        engine.PerceiveObject(1, 2, 25f, out var potential);
        Assert.Equal(0.4933f, potential[EmotionKind.Enmity], precision: 4);
        Assert.Equal(0.4933f, engine.GetState(1).Emotions[EmotionKind.Enmity], precision: 4);
    }

    [Fact]
    public void PerceiveObject_InSameStepAsEvent_BothEmotionsCoexist()
    {
        // B-1, момент t=30: событие ⟨3, Help(+0.6), 1⟩ и встреча с NPC 3 в одном шаге
        // (ADR-015): Joy = 0.75 и Enmity = 0.60 одновременно. Встреча читает Liking(1→3)
        // до применения дельты шага — двухфазность делает значение независимым от порядка
        // восприятий внутри момента.
        var (engine, _) = CreateStand();

        engine.BeginInteractionStep();
        engine.Perceive(1, GameEvent.Occurred(3, Help, 1), 30f);
        engine.PerceiveObject(1, 3, 30f);
        engine.EndInteractionStep();

        var state = engine.GetState(1);
        Assert.Equal(0.75f, state.Emotions[EmotionKind.Joy], precision: 4);
        Assert.Equal(0.60f, state.Emotions[EmotionKind.Enmity], precision: 4);
    }

    [Fact]
    public void PerceiveObject_Self_AffectionOrEnmityForEmotionCapableSelf()
    {
        // B-1: сам воспринимающий — эмоционально-способная цель («ourselves», OCC-2e, гл. 8,
        // с. 178): self-attitude ±0.50 даёт Affection/Enmity = 0.5000, но никогда
        // Appreciation/Distaste — критерий способности, а не источник оценки.
        var (engine, _) = CreateStand();
        engine.GetState(1).Appraisal.SetAttitude(1, 0.50f);
        engine.PerceiveObject(1, 1, 0f);
        var afterPositive = engine.GetState(1);
        Assert.Equal(0.50f, afterPositive.Emotions[EmotionKind.Affection], precision: 4);
        Assert.Equal(0f, afterPositive.Emotions[EmotionKind.Appreciation]);
        Assert.Equal(0f, afterPositive.Emotions[EmotionKind.Distaste]);

        engine.GetState(1).Appraisal.SetAttitude(1, -0.50f);
        engine.PerceiveObject(1, 1, 1f);
        var afterNegative = engine.GetState(1);
        Assert.Equal(0.50f, afterNegative.Emotions[EmotionKind.Enmity], precision: 4);
        Assert.Equal(0f, afterNegative.Emotions[EmotionKind.Distaste]);
        Assert.Equal(1, afterNegative.CauseOf(EmotionKind.Enmity));
    }

    [Fact]
    public void PerceiveObject_NonNpcTarget_AppreciationAndDistasteNotAffection()
    {
        // B-2: не-NPC узлы — Appreciation/Distaste: положительный attitude +0.80 даёт
        // Appreciation = 0.8000 (не Affection), отрицательный −0.65 — Distaste = 0.6500.
        var (engine, _) = CreateObjectStand();

        engine.PerceiveObject(1, 100, 0f);
        var afterPositive = engine.GetState(1);
        Assert.Equal(0.80f, afterPositive.Emotions[EmotionKind.Appreciation], precision: 4);
        Assert.Equal(0f, afterPositive.Emotions[EmotionKind.Affection]);

        engine.PerceiveObject(1, 101, 1f);
        var afterNegative = engine.GetState(1);
        Assert.Equal(0.65f, afterNegative.Emotions[EmotionKind.Distaste], precision: 4);
        Assert.Equal(0f, afterNegative.Emotions[EmotionKind.Enmity]);
    }

    [Fact]
    public void PerceiveObject_NonNpcTarget_ZeroAndSubThresholdPotentials()
    {
        // B-2: attitude 0.00 → нулевой вектор; attitude +0.20 → потенциал 0.2000 без
        // переживания (строгое > порога 0.2, ADR-013).
        var (engine, _) = CreateObjectStand();

        engine.PerceiveObject(1, 102, 0f, out var zeroPotential);
        Assert.Equal(EmotionVector.Zero, zeroPotential);
        Assert.Equal(0f, engine.GetState(1).Emotions[EmotionKind.Appreciation]);

        engine.PerceiveObject(1, 103, 1f, out var subThresholdPotential);
        Assert.Equal(0.20f, subThresholdPotential[EmotionKind.Appreciation], precision: 4);
        Assert.Equal(0f, engine.GetState(1).Emotions[EmotionKind.Appreciation]);
    }

    [Fact]
    public void PerceiveObject_EventOnObject_DoesNotTriggerAttraction()
    {
        // B-2: разрушение объекта (событие ⟨2, Destroy(−0.8), 100⟩) даёт Distress = 0.8000
        // по ветви желательности и НЕ запускает Attraction — событие и объект живут раздельно.
        var (engine, _) = CreateObjectStand();

        engine.Perceive(1, GameEvent.Occurred(2, Destroy, 100), 0f);

        var state = engine.GetState(1);
        Assert.Equal(0.80f, state.Emotions[EmotionKind.Distress], precision: 4);
        Assert.Equal(0f, state.Emotions[EmotionKind.Appreciation]);
        Assert.Equal(0f, state.Emotions[EmotionKind.Distaste]);
        Assert.Equal(0f, state.Emotions[EmotionKind.Affection]);
        Assert.Equal(0f, state.Emotions[EmotionKind.Enmity]);
    }

    [Fact]
    public void PerceiveObject_NoPersonalityModulation()
    {
        // B-2: ветвь Attraction личностью не модулируется (ADR-018) — экстраверт и нейротик
        // получают те же значения, что и нейтральная личность, побитово.
        float neutral = PerceiveAppreciationWith(new Personality(0f, 0f));
        float extravert = PerceiveAppreciationWith(new Personality(1f, 0f));
        float neurotic = PerceiveAppreciationWith(new Personality(0f, 1f));

        Assert.Equal(neutral, extravert);
        Assert.Equal(neutral, neurotic);
        Assert.Equal(0.80f, neutral);

        static float PerceiveAppreciationWith(Personality personality)
        {
            var (engine, _) = CreateObjectStand(personality);
            engine.PerceiveObject(1, 100, 0f);
            return engine.GetState(1).Emotions[EmotionKind.Appreciation];
        }
    }
}
