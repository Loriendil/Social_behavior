using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Dynamics.Rules;
using RelationshipCore.Graphs;
using RelationshipCore.Groups;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Подэтап S1 «O'Connor-синергия» (TASK_GLM_oconnor_synergy_s1.md §6, ADR-020): косвенные
/// Fortunes-of-others из убеждений о третьих лицах (пиллар 1) и когнитивная единица
/// «формальное Я» с MembershipBelief/KnowMembership (пиллар 2). Числа контрольных
/// сценариев выведены из формул спецификации (среднее геометрическое, noisy-OR,
/// ConflictAttenuation = 0.75, DisassociationFactor = 0.6).
/// </summary>
public class OConnorSynergyTests
{
    private const int Vasya = 1;

    // ===================== Сценарий 1/2: муж-тиран (OCC-2e, с. 86) =====================

    private static (SocialDynamicsEngine Engine, ActionId Action) CreateTyrantStand()
    {
        const int Alisa = 2, Husband = 3, S1 = 4, S2 = 5;
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var action = new ActionId(1);
        actions.SetEffect(action, -0.9f);
        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { Vasya, Alisa, Husband, S1, S2 })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        // L(Вася→Алиса)=+0.7; Merit(Алиса)=+0.5. Отношения к рассказчикам задают доверие:
        // S1 малознаком (нейтральное отношение → trust 0.3), S2 — близкий друг
        // (L=+0.8, F=0.5, S=0.5 → trust 0.74).
        engine.SetInitialRelation(Vasya, Alisa, new SocialRelation(0.7f, 0f, 0f, 0f));
        engine.GetState(Vasya).Appraisal.SetMerit(Alisa, 0.5f);
        engine.SetInitialRelation(Vasya, S1, SocialRelation.Neutral);
        engine.SetInitialRelation(Vasya, S2, new SocialRelation(0.8f, 0f, 0.5f, 0.5f));

        return (engine, action);
    }

    private static KnowledgeItem TyrantRumor(float liking, float certainty, int sourceId, float time) => new(
        fromId: 2, toId: 3,
        relationship: new SocialRelation(liking, 0f, 0f, 0f),
        certainty, sourceId, time);

    [Fact]
    public void Scenario1_TyrantHuband_RumorFromStranger_IndirectSorryFor()
    {
        // Слух от малознакомого S1 (trust 0.3, c 0.6) записал косвенное L(Алиса→Муж)=+0.8.
        // Событие (effect −0.9, пациент Муж) → d_other кандидата = −√(0.8·0.9) = −0.848528;
        // SorryFor = NoisyOr(√(0.7·0.8485), √(0.5·0.8485)) = 0.920054; Distress = 0.921298.
        // Переживаются SorryFor (причина Алиса) и Distress; прямой кандидат молчит
        // (L(Вася→Муж) нет, Merit(Муж) нет → только ослабленный Well-being 0.45).
        var (engine, action) = CreateTyrantStand();
        var p = new RumorParameters { TrustFloor = 0.05f };
        Assert.True(engine.ReceiveRumor(Vasya, TyrantRumor(+0.8f, 0.6f, sourceId: 4, time: 0f), 0f, p));

        engine.Perceive(Vasya, new GameEvent(GameEvent.NoAgent, action, patientId: 3, EventStatus.Occurred, 1f), 1f);

        var state = engine.GetState(Vasya);
        Assert.Equal(0.920054f, state.Emotions[EmotionKind.SorryFor], precision: 5);
        Assert.Equal(0.921298f, state.Emotions[EmotionKind.Distress], precision: 5);
        Assert.Equal(0f, state.Emotions[EmotionKind.HappyFor]);
        Assert.Equal(AlisaCause, state.CauseOf(EmotionKind.SorryFor));
        Assert.Null(state.CauseOf(EmotionKind.Distress)); // NoAgent — причины нет
    }

    [Fact]
    public void Scenario2_TyrantHusband_StrongerRumorFromFriend_IndirectHappyFor()
    {
        // Друг S2 (trust 0.74, c 1.0) опровергает: L(Алиса→Муж)=−0.8; вес 0.592 > 0.144 →
        // принят, заменил тот же слот. d_other = +0.848528 → HappyFor = 0.920054,
        // Joy = 0.921298; причина HappyFor — Алиса.
        var (engine, action) = CreateTyrantStand();
        var p = new RumorParameters { TrustFloor = 0.05f };
        Assert.True(engine.ReceiveRumor(Vasya, TyrantRumor(+0.8f, 0.6f, sourceId: 4, time: 0f), 0f, p));

        Assert.True(engine.ReceiveRumor(Vasya, TyrantRumor(-0.8f, 1.0f, sourceId: 5, time: 1f), 1f, p));

        engine.Perceive(Vasya, new GameEvent(GameEvent.NoAgent, action, patientId: 3, EventStatus.Occurred, 1f), 2f);

        var state = engine.GetState(Vasya);
        Assert.Equal(0.920054f, state.Emotions[EmotionKind.HappyFor], precision: 5);
        Assert.Equal(0.921298f, state.Emotions[EmotionKind.Joy], precision: 5);
        Assert.Equal(0f, state.Emotions[EmotionKind.SorryFor]);
        Assert.Equal(AlisaCause, state.CauseOf(EmotionKind.HappyFor));
        Assert.Null(state.CauseOf(EmotionKind.Joy)); // NoAgent — причины нет
    }

    private const int AlisaCause = 2;

    // ===================== Сценарий 3: разбитая ваза =====================

    private static (SocialDynamicsEngine Engine, ActionId Action) CreateVaseStand()
    {
        const int Alisa = 2, Petya = 3, Igor = 4, Hooligan = 5, Vase = 100;
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var action = new ActionId(1);
        actions.SetEffect(action, -0.9f);
        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { Vasya, Alisa, Petya, Igor, Hooligan })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        graph.AddNode(new Node(Vase)); // объект: не NPC

        // Симпатии Васи к третьим лицам; косвенные убеждения об их отношении к вазе.
        engine.SetInitialRelation(Vasya, Alisa, new SocialRelation(0.8f, 0f, 0f, 0f));
        engine.SetInitialRelation(Vasya, Petya, new SocialRelation(0.3f, 0f, 0f, 0f));
        engine.SetInitialRelation(Vasya, Igor, new SocialRelation(-0.7f, 0f, 0f, 0f));
        graph.AddEdge(
            graph.GetNode(Vasya)!, new Edge(graph.GetNode(Alisa)!, graph.GetNode(Vase)!, new SocialRelation(0.9f, 0f, 0f, 0f)));
        graph.AddEdge(
            graph.GetNode(Vasya)!, new Edge(graph.GetNode(Petya)!, graph.GetNode(Vase)!, new SocialRelation(0.6f, 0f, 0f, 0f)));
        graph.AddEdge(
            graph.GetNode(Vasya)!, new Edge(graph.GetNode(Igor)!, graph.GetNode(Vase)!, new SocialRelation(0.8f, 0f, 0f, 0f)));

        // Вася осуждает действие хулигана; attitude(Вася→Ваза) не задан (0).
        engine.GetState(Vasya).Appraisal.SetPraise(action, -0.7f);

        return (engine, action);
    }

    [Fact]
    public void Scenario3_BrokenVase_ThreeIndirectCandidates_AndCompoundAnger()
    {
        // Три кандидата: Алиса (L=+0.8, ind=+0.9) → SorryFor 0.848528; Петя (L=+0.3,
        // ind=+0.6) → 0.469525; Игорь (L=−0.7, ind=+0.8) → Schadenfreude 0.770694.
        // Сопутствующий Well-being: Distress = max(0.85, 0.517, 0) = 0.85; Joy от Игоря
        // (desired-for-self 0.774) — следствие формул, в таблице спецификации не указан.
        // Reproach = 0.7 (атрибуция к Хулигану) + Distress → Anger = 0.955.
        var (engine, action) = CreateVaseStand();

        engine.Perceive(Vasya, GameEvent.Occurred(agentId: 5, action, patientId: 100), 0f);

        var state = engine.GetState(Vasya);
        Assert.Equal(0.848528f, state.Emotions[EmotionKind.SorryFor], precision: 5);
        Assert.Equal(0.770694f, state.Emotions[EmotionKind.Schadenfreude], precision: 5);
        Assert.Equal(0.85f, state.Emotions[EmotionKind.Distress], precision: 5);
        Assert.Equal(0.774264f, state.Emotions[EmotionKind.Joy], precision: 5); // формула: (0.7+0.848528)/2
        Assert.Equal(0.7f, state.Emotions[EmotionKind.Reproach], precision: 5);
        Assert.Equal(0.955f, state.Emotions[EmotionKind.Anger], precision: 5);

        // Независимые причины: SorryFor — Алиса, Schadenfreude — Игорь, атрибуция — Хулиган;
        // объект-ваза (100) не назначается причиной косвенных Fortunes.
        Assert.Equal(2, state.CauseOf(EmotionKind.SorryFor));
        Assert.Equal(4, state.CauseOf(EmotionKind.Schadenfreude));
        Assert.Equal(5, state.CauseOf(EmotionKind.Reproach));
        Assert.Equal(5, state.CauseOf(EmotionKind.Anger));
        Assert.Equal(5, state.CauseOf(EmotionKind.Distress));
        Assert.Null(state.CauseOf(EmotionKind.HappyFor));

        // Составная Anger к Хулигану сдвигает отношение только через атрибуцию и
        // Well-being: Fortunes-компоненты в дельту не входят (7A).
        var liking = engine.GetCurrentRelation(Vasya, 5)!.Liking;
        Assert.True(liking < 0f, "Дельта к Хулигану должна быть отрицательной (Reproach/Distress).");
    }

    [Fact]
    public void Scenario3_Isolation_OtherPerceiversHaveOwnBeliefsOnly()
    {
        // Изоляция (S1 §2.1): Perceive оценивает строго одного воспринимающего. Алиса и
        // Петя воспринимают то же событие своими вызовами — убеждения Васи о них для их
        // собственных векторов невидимы; без собственных косвенных рёбер Fortunes нет.
        var (engine, action) = CreateVaseStand();

        engine.Perceive(2, GameEvent.Occurred(agentId: 5, action, patientId: 100), 0f);
        engine.Perceive(3, GameEvent.Occurred(agentId: 5, action, patientId: 100), 0f);
        engine.Perceive(4, GameEvent.Occurred(agentId: 5, action, patientId: 100), 0f);

        Assert.Equal(0f, engine.GetState(2).Emotions[EmotionKind.SorryFor]);
        Assert.Equal(0f, engine.GetState(2).Emotions[EmotionKind.Schadenfreude]);
        Assert.Equal(0f, engine.GetState(3).Emotions[EmotionKind.SorryFor]);
        Assert.Equal(0f, engine.GetState(4).Emotions[EmotionKind.Schadenfreude]);
    }

    [Fact]
    public void Scenario3_TieBreak_SmallerEntityIdWins_IndependentOfEdgeOrder()
    {
        // Два кандидата с равными потенциалами: побеждает меньший EntityId, независимо от
        // порядка добавления рёбер в DeepGraph.
        static (SocialDynamicsEngine Engine, ActionId Action) Build(bool reverseOrder)
        {
            const int Alisa = 2, CopyOfAlisa = 3, Vase = 100;
            var graph = new DeepGraph();
            var actions = new ActionDictionary();
            var action = new ActionId(1);
            actions.SetEffect(action, -0.9f);
            var engine = new SocialDynamicsEngine(graph, actions);
            foreach (var id in new[] { Vasya, Alisa, CopyOfAlisa })
            {
                graph.AddNode(new Node(id));
                engine.RegisterNpc(id);
            }

            graph.AddNode(new Node(Vase));
            engine.SetInitialRelation(Vasya, Alisa, new SocialRelation(0.7f, 0f, 0f, 0f));
            engine.SetInitialRelation(Vasya, CopyOfAlisa, new SocialRelation(0.7f, 0f, 0f, 0f));

            var first = new Edge(graph.GetNode(Alisa)!, graph.GetNode(Vase)!, new SocialRelation(0.8f, 0f, 0f, 0f));
            var second = new Edge(graph.GetNode(CopyOfAlisa)!, graph.GetNode(Vase)!, new SocialRelation(0.8f, 0f, 0f, 0f));
            var owner = graph.GetNode(Vasya)!;
            if (reverseOrder)
            {
                graph.AddEdge(owner, second);
                graph.AddEdge(owner, first);
            }
            else
            {
                graph.AddEdge(owner, first);
                graph.AddEdge(owner, second);
            }

            return (engine, action);
        }

        foreach (bool reverseOrder in new[] { false, true })
        {
            var (engine, action) = Build(reverseOrder);
            engine.Perceive(Vasya, GameEvent.Occurred(agentId: 5, action, patientId: 100), 0f);

            var state = engine.GetState(Vasya);
            // Оба кандидата идентичны → потенциалы равны → причина — меньший EntityId (2).
            Assert.Equal(2, state.CauseOf(EmotionKind.SorryFor));
            Assert.Equal(0.770694f, state.Emotions[EmotionKind.SorryFor], precision: 5);
        }
    }

    // ===================== Пиллар 2: когнитивная единица =====================

    private static (SocialDynamicsEngine Engine, ActionId Action) CreateUnitStand(
        float solidarityToAgent, float solidarityToGroup = 0f, bool withMembership = true)
    {
        const int Investigator = 1, Prosecutor = 2, Prosecution = 3;
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var action = new ActionId(1);
        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { Investigator, Prosecutor })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        graph.AddNode(new Node(Prosecution)); // группа — обычный узел
        // Объективное членство следователя в прокуратуре.
        graph.AddDirectEdge(new Edge(graph.GetNode(Investigator)!, graph.GetNode(Prosecution)!, MemberRelationship.Instance));
        engine.SetInitialRelation(Investigator, Prosecutor, new SocialRelation(0f, 0f, 0f, solidarityToAgent));
        if (solidarityToGroup != 0f)
        {
            engine.SetInitialRelation(Investigator, Prosecution, new SocialRelation(0f, 0f, 0f, solidarityToGroup));
        }

        if (withMembership)
        {
            Assert.True(engine.KnowMembership(Investigator, Prosecutor, Prosecution, isMember: true, 1f, Investigator, 0f));
        }

        return (engine, action);
    }

    [Fact]
    public void Scenario4_CognitiveUnit_PrideAndSelfReproachAsymmetry()
    {
        // u = 0.85: Pride = 0.8·0.85 = 0.680, SelfReproach = 0.8·0.85·0.6 = 0.408 — оба
        // переживаются (Strict > 0.2), SelfReproach < Pride.
        // u = 0.40: Pride = 0.320 (переживается), SelfReproach = 0.192 — потенциал есть,
        // но ниже порога (дистанцирование, OCC-2e с. 155) → не переживается.
        // u = 0: только Admiration/Reproach.
        foreach ((float solidarity, float expectedPride, float expectedSelfReproach, bool selfReproachExperienced) in new[]
        {
            (0.85f, 0.68f, 0.408f, true),
            (0.40f, 0.32f, 0.192f, false),
        })
        {
            var (engine, action) = CreateUnitStand(solidarity);
            engine.GetState(1).Appraisal.SetPraise(action, 0.8f);
            engine.Perceive(1, GameEvent.Occurred(agentId: 2, action, patientId: 1), 0f, out var proud);
            var state = engine.GetState(1);
            Assert.Equal(0.8f, state.Emotions[EmotionKind.Admiration], precision: 5);
            Assert.Equal(expectedPride, proud[EmotionKind.Pride], precision: 5);
            Assert.Equal(expectedPride, state.Emotions[EmotionKind.Pride], precision: 5);
            Assert.Equal(2, state.CauseOf(EmotionKind.Pride));

            engine.GetState(1).Appraisal.SetPraise(action, -0.8f);
            engine.Perceive(1, GameEvent.Occurred(agentId: 2, action, patientId: 1), 1f, out var ashamed);
            state = engine.GetState(1);
            Assert.Equal(0.8f, state.Emotions[EmotionKind.Reproach], precision: 5);
            Assert.Equal(expectedSelfReproach, ashamed[EmotionKind.SelfReproach], precision: 5);
            if (selfReproachExperienced)
            {
                // Причина пишется только возникшей компонентой (ADR-016): подпороговый
                // SelfReproach причину не записывает.
                Assert.Equal(2, state.CauseOf(EmotionKind.SelfReproach));
                Assert.Equal(expectedSelfReproach, state.Emotions[EmotionKind.SelfReproach], precision: 5);
            }
            else
            {
                Assert.Equal(0f, state.Emotions[EmotionKind.SelfReproach]);
            }
        }

        // Формальный прокурор (u = 0): только фактическая атрибуция, «формального Я» нет.
        var (formal, formalAction) = CreateUnitStand(solidarityToAgent: 0.85f, withMembership: false);
        formal.GetState(1).Appraisal.SetPraise(formalAction, 0.8f);
        formal.Perceive(1, GameEvent.Occurred(agentId: 2, formalAction, patientId: 1), 0f);
        Assert.Equal(0.8f, formal.GetState(1).Emotions[EmotionKind.Admiration], precision: 5);
        Assert.Equal(0f, formal.GetState(1).Emotions[EmotionKind.Pride]);
        Assert.Equal(0f, formal.GetState(1).Emotions[EmotionKind.SelfReproach]);
    }

    [Fact]
    public void Scenario5_Checkpoint_MembershipBeliefSwitchesUnit()
    {
        // Unknown → u=0 → Pride-потенциал 0; первичное BelievedMember → u=0.8 → потенциал
        // Pride=0.640 (переживается); первичное разоблачение (равная certainty!) →
        // BelievedNotMember → потенциал Pride=0. Потенциалы — по таблице спецификации;
        // состояние после разоблачения содержит лишь затухший остаток прежнего Pride.
        var (engine, action) = CreateUnitStand(solidarityToAgent: 0f, solidarityToGroup: 0.8f, withMembership: false);
        engine.GetState(1).Appraisal.SetPraise(action, 0.8f);
        var evt = GameEvent.Occurred(agentId: 2, action, patientId: 1);

        engine.Perceive(1, evt, 0f, out var before);
        Assert.Equal(0f, before[EmotionKind.Pride]);

        Assert.True(engine.KnowMembership(1, 2, 3, isMember: true, certainty: 1f, sourceId: 1, time: 0f));
        engine.Perceive(1, evt, 1f, out var believed);
        Assert.Equal(0.64f, believed[EmotionKind.Pride], precision: 5);
        Assert.Equal(0.64f, engine.GetState(1).Emotions[EmotionKind.Pride], precision: 5);

        // Первичное разоблачение равной certainty принимается безусловно.
        Assert.True(engine.KnowMembership(1, 2, 3, isMember: false, certainty: 1f, sourceId: 1, time: 1f));
        engine.Perceive(1, evt, 2f, out var exposed);
        Assert.Equal(0f, exposed[EmotionKind.Pride]);
    }

    [Fact]
    public void Scenario6_UnitStrength_MaxOfSolidarities()
    {
        // Различающий тест [П]: u = max(Solidarity(perceiver→G)=0, Solidarity(perceiver→agent)=0.9) = 0.9
        // → Pride = 0.8·0.9 = 0.72.
        var (engine, action) = CreateUnitStand(solidarityToAgent: 0.9f, solidarityToGroup: 0f);
        engine.GetState(1).Appraisal.SetPraise(action, 0.8f);
        engine.Perceive(1, GameEvent.Occurred(agentId: 2, action, patientId: 1), 0f);

        Assert.Equal(0.72f, engine.GetState(1).Emotions[EmotionKind.Pride], precision: 5);
    }

    // ===================== Override и границы ветви =====================

    [Fact]
    public void ExplicitZeroDesirabilityForOther_ZeroesDirectCandidateOnly()
    {
        // КРИТИЧЕСКИЙ инвариант S1 §2.4: явный PresumedDesirabilityForOther = 0 обнуляет
        // ТОЛЬКО прямого кандидата; косвенные (Алиса) продолжают работать. Ранний
        // return default, прекращающий поиск кандидатов, запрещён (тест регрессионности
        // §9.2.1 откатывает именно его).
        var (engine, action) = CreateTyrantStand();
        var p = new RumorParameters { TrustFloor = 0.05f };
        Assert.True(engine.ReceiveRumor(Vasya, TyrantRumor(+0.8f, 0.6f, sourceId: 4, time: 0f), 0f, p));

        engine.Perceive(
            Vasya, new GameEvent(GameEvent.NoAgent, action, patientId: 3, EventStatus.Occurred, 1f), 1f,
            new EventAppraisalOverride(presumedDesirabilityForOther: 0f));

        var state = engine.GetState(Vasya);
        Assert.Equal(0.920054f, state.Emotions[EmotionKind.SorryFor], precision: 5);
        Assert.Equal(0.921298f, state.Emotions[EmotionKind.Distress], precision: 5);
        Assert.Equal(AlisaCause, state.CauseOf(EmotionKind.SorryFor));
    }

    [Fact]
    public void ExplicitZeroDesirabilityForOther_NoCandidates_TotalZero()
    {
        // Прямой обнулён, косвенных нет → Fortunes и сопутствующий Well-being равны нулю.
        var (engine, action) = CreateTyrantStand();

        engine.Perceive(
            Vasya, new GameEvent(GameEvent.NoAgent, action, patientId: 3, EventStatus.Occurred, 1f), 1f,
            new EventAppraisalOverride(presumedDesirabilityForOther: 0f));

        var state = engine.GetState(Vasya);
        Assert.Equal(0f, state.Emotions[EmotionKind.SorryFor]);
        Assert.Equal(0f, state.Emotions[EmotionKind.HappyFor]);
        Assert.Equal(0f, state.Emotions[EmotionKind.Distress]);
        Assert.Equal(0f, state.Emotions[EmotionKind.Joy]);
    }

    [Fact]
    public void DirectDeservingness_DoesNotLeakIntoIndirectCandidates()
    {
        // Явный Deservingness относится строго к прямому пациенту: косвенный кандидат
        // (Алиса) считает заслуженность из фонового Merit(Алиса)=+0.5 → D=−0.5 — числа
        // сценария 1 не меняются.
        var (engine, action) = CreateTyrantStand();
        var p = new RumorParameters { TrustFloor = 0.05f };
        Assert.True(engine.ReceiveRumor(Vasya, TyrantRumor(+0.8f, 0.6f, sourceId: 4, time: 0f), 0f, p));

        engine.Perceive(
            Vasya, new GameEvent(GameEvent.NoAgent, action, patientId: 3, EventStatus.Occurred, 1f), 1f,
            new EventAppraisalOverride(deservingness: 0.9f));

        var state = engine.GetState(Vasya);
        Assert.Equal(0.920054f, state.Emotions[EmotionKind.SorryFor], precision: 5);
    }

    [Fact]
    public void IndirectCandidates_InactiveForProspectiveAndDisconfirmed()
    {
        // Граница ветви: только Occurred. Prospective/Disconfirmed при пациенте-другом-NPC
        // идут прежней Prospect-логикой — косвенные кандидаты не вычисляются.
        var (engine, action) = CreateTyrantStand();
        var p = new RumorParameters { TrustFloor = 0.05f };
        Assert.True(engine.ReceiveRumor(Vasya, TyrantRumor(+0.8f, 0.6f, sourceId: 4, time: 0f), 0f, p));

        engine.Perceive(Vasya, new GameEvent(GameEvent.NoAgent, action, patientId: 3, EventStatus.Prospective, 0.5f), 1f);
        Assert.Equal(0f, engine.GetState(Vasya).Emotions[EmotionKind.SorryFor]);
        Assert.Equal(0f, engine.GetState(Vasya).Emotions[EmotionKind.Fear]); // L(Вася→Муж)=0 — нет и Prospect
    }

    [Fact]
    public void IndirectEdgeFromNonNpc_Ignored()
    {
        // Автор косвенного отношения — не-NPC узел (объект): кандидат игнорируется.
        const int Vase = 100, Object2 = 101;
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var action = new ActionId(1);
        actions.SetEffect(action, -0.9f);
        var engine = new SocialDynamicsEngine(graph, actions);
        graph.AddNode(new Node(Vasya));
        engine.RegisterNpc(Vasya);
        graph.AddNode(new Node(Vase));
        graph.AddNode(new Node(Object2));

        engine.SetInitialRelation(Vasya, Vasya, SocialRelation.Neutral);
        var objectNode = graph.GetNode(Object2)!;
        graph.AddEdge(graph.GetNode(Vasya)!, new Edge(objectNode, graph.GetNode(Vase)!, new SocialRelation(0.8f, 0f, 0f, 0f)));

        engine.Perceive(Vasya, GameEvent.Occurred(agentId: 5, action, patientId: 100), 0f);

        Assert.Equal(0f, engine.GetState(Vasya).Emotions[EmotionKind.SorryFor]);
    }

    // ===================== Причины: сохранение и подпорог =====================

    [Fact]
    public void Cause_NotRewrittenWhenResidualNotBeaten()
    {
        // ADR-016: причина обновляется только при строгом перебивании остатка. Первое
        // событие — SorryFor 0.920054 (причина Алиса); после затухания второе событие с
        // меньшим потенциалом причины не перезаписывает.
        var (engine, action) = CreateTyrantStand();
        var p = new RumorParameters { TrustFloor = 0.05f };
        Assert.True(engine.ReceiveRumor(Vasya, TyrantRumor(+0.8f, 0.6f, sourceId: 4, time: 0f), 0f, p));
        engine.Perceive(Vasya, new GameEvent(GameEvent.NoAgent, action, patientId: 3, EventStatus.Occurred, 1f), 1f);
        Assert.Equal(AlisaCause, engine.GetState(Vasya).CauseOf(EmotionKind.SorryFor));

        // Второе событие с той же кандидатурией, но в более ранний момент имеет меньший
        // масштаб (Certainty 0.4): 0.920054·0.4 = 0.368 < затухшего остатка.
        engine.Perceive(Vasya, new GameEvent(GameEvent.NoAgent, action, patientId: 3, EventStatus.Occurred, 0.4f), 3f);

        Assert.Equal(AlisaCause, engine.GetState(Vasya).CauseOf(EmotionKind.SorryFor));
    }

    [Fact]
    public void Cause_SubthresholdCandidate_NotRewritten()
    {
        // Подпороговый потенциал не переживается и причину не перезаписывает (ADR-016):
        // Certainty 0.2 → SorryFor 0.184 ≤ порога.
        var (engine, action) = CreateTyrantStand();
        var p = new RumorParameters { TrustFloor = 0.05f };
        Assert.True(engine.ReceiveRumor(Vasya, TyrantRumor(+0.8f, 0.6f, sourceId: 4, time: 0f), 0f, p));
        engine.Perceive(Vasya, new GameEvent(GameEvent.NoAgent, action, patientId: 3, EventStatus.Occurred, 0.2f), 0f);

        var state = engine.GetState(Vasya);
        Assert.Equal(0f, state.Emotions[EmotionKind.SorryFor]);
        Assert.Null(state.CauseOf(EmotionKind.SorryFor));
    }

    // ===================== Прежний пользовательский источник =====================

    [Fact]
    public void LegacyDesirabilitySource_CalledOnce_DirectPatientCause()
    {
        // Прежний IDesirabilitySource (без агрегации): вызывается ровно один раз, результат
        // прежний, причина Fortunes — доказанно прямой пациент; косвенные кандидаты для
        // него не вычисляются.
        var (engine, action) = CreateTyrantStand();
        var p = new RumorParameters { TrustFloor = 0.05f };
        Assert.True(engine.ReceiveRumor(Vasya, TyrantRumor(+0.8f, 0.6f, sourceId: 4, time: 0f), 0f, p));
        var legacy = new CountingLegacySource();
        engine.DesirabilitySource = legacy;

        engine.Perceive(Vasya, new GameEvent(GameEvent.NoAgent, action, patientId: 3, EventStatus.Occurred, 1f), 1f);

        Assert.Equal(1, legacy.Calls);
        var state = engine.GetState(Vasya);
        // Оценка заглушки: FortunesNegative = 0.5 → SorryFor = 0.5, причина — пациент (3).
        Assert.Equal(0.5f, state.Emotions[EmotionKind.SorryFor], precision: 5);
        Assert.Equal(3, state.CauseOf(EmotionKind.SorryFor));
    }

    private sealed class CountingLegacySource : IDesirabilitySource
    {
        public int Calls { get; private set; }

        public DesirabilityAssessment Evaluate(in DesirabilityContext context)
        {
            Calls++;
            return new DesirabilityAssessment(
                wellBeingPositive: 0f, wellBeingNegative: 0.6f, presumedOther: -0.5f,
                fortunesPositive: 0f, fortunesNegative: 0.5f, hasFortunesOfOthers: true);
        }
    }

    // ===================== Смешанные чувства от разных кандидатов =====================

    private static (SocialDynamicsEngine Engine, ActionId Action) CreateMixedStand()
    {
        const int FriendA = 2, FriendB = 3, Patient = 4;
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var action = new ActionId(1);
        actions.SetEffect(action, -0.9f);
        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { Vasya, FriendA, FriendB, Patient })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        // Кандидат A: A не любит пациента (ind −0.8) → d_other = +0.8485 (пациенту «повезло»);
        // Вася любит A → HappyFor. Кандидат B: B любит пациента (ind +0.8) → d_other = −0.8485;
        // Вася любит B → SorryFor.
        engine.SetInitialRelation(Vasya, FriendA, new SocialRelation(0.7f, 0f, 0f, 0f));
        engine.SetInitialRelation(Vasya, FriendB, new SocialRelation(0.7f, 0f, 0f, 0f));
        var owner = graph.GetNode(Vasya)!;
        graph.AddEdge(owner, new Edge(graph.GetNode(FriendA)!, graph.GetNode(Patient)!, new SocialRelation(-0.8f, 0f, 0f, 0f)));
        graph.AddEdge(owner, new Edge(graph.GetNode(FriendB)!, graph.GetNode(Patient)!, new SocialRelation(0.8f, 0f, 0f, 0f)));

        return (engine, action);
    }

    [Fact]
    public void MixedFeelings_HappyForAndSorryFor_FromDifferentCandidates()
    {
        var (engine, action) = CreateMixedStand();

        engine.Perceive(Vasya, new GameEvent(GameEvent.NoAgent, action, patientId: 4, EventStatus.Occurred, 1f), 0f);

        var state = engine.GetState(Vasya);
        Assert.Equal(0.770694f, state.Emotions[EmotionKind.HappyFor], precision: 5);
        Assert.Equal(0.770694f, state.Emotions[EmotionKind.SorryFor], precision: 5);
        Assert.Equal(2, state.CauseOf(EmotionKind.HappyFor));
        Assert.Equal(3, state.CauseOf(EmotionKind.SorryFor));
    }

    [Fact]
    public void MixedFeelings_ResentmentAndSchadenfreude_FromDifferentCandidates()
    {
        // Оба кандидата неприятны Васе: A — d_other>0 (незаслуженная удача врага) →
        // Resentment; B — d_other<0 (беда врага) → Schadenfreude.
        var (engine, action) = CreateMixedStand();
        engine.SetInitialRelation(Vasya, 2, new SocialRelation(-0.7f, 0f, 0f, 0f));
        engine.SetInitialRelation(Vasya, 3, new SocialRelation(-0.7f, 0f, 0f, 0f));

        engine.Perceive(Vasya, new GameEvent(GameEvent.NoAgent, action, patientId: 4, EventStatus.Occurred, 1f), 0f);

        var state = engine.GetState(Vasya);
        Assert.Equal(0.770694f, state.Emotions[EmotionKind.Resentment], precision: 5);
        Assert.Equal(0.770694f, state.Emotions[EmotionKind.Schadenfreude], precision: 5);
        Assert.Equal(2, state.CauseOf(EmotionKind.Resentment));
        Assert.Equal(3, state.CauseOf(EmotionKind.Schadenfreude));
    }

    // ===================== Защита FromOwnEmotion (3-I) =====================

    [Fact]
    public void FromOwnEmotion_PrideContributionSuppressedWhenAdmirationAlive()
    {
        // Admiration 0.8 + Pride 0.68: дельту несёт только Admiration (Pride вычтен из
        // Liking и Dominance) — нет двойного счёта.
        var withPride = EmotionVector.Zero
            .With(EmotionKind.Admiration, 0.8f)
            .With(EmotionKind.Pride, 0.68f);
        var onlyAdmiration = EmotionVector.Zero.With(EmotionKind.Admiration, 0.8f);

        var withPrideDelta = SocialRelationRules.FromOwnEmotion(withPride);
        var onlyAdmirationDelta = SocialRelationRules.FromOwnEmotion(onlyAdmiration);

        Assert.Equal(onlyAdmirationDelta.Liking, withPrideDelta.Liking, precision: 5);
        Assert.Equal(onlyAdmirationDelta.Dominance, withPrideDelta.Dominance, precision: 5);
    }

    [Fact]
    public void FromOwnEmotion_SelfReproachSuppressedWhenReproachAlive()
    {
        // Reproach 0.8 + SelfReproach 0.408: вклад SelfReproach снят с Liking, Dominance и
        // Solidarity (дельту несут Reproach/Anger).
        var both = EmotionVector.Zero
            .With(EmotionKind.Reproach, 0.8f)
            .With(EmotionKind.SelfReproach, 0.408f);
        var onlyReproach = EmotionVector.Zero.With(EmotionKind.Reproach, 0.8f);

        var bothDelta = SocialRelationRules.FromOwnEmotion(both);
        var onlyReproachDelta = SocialRelationRules.FromOwnEmotion(onlyReproach);

        Assert.Equal(onlyReproachDelta.Liking, bothDelta.Liking, precision: 5);
        Assert.Equal(onlyReproachDelta.Dominance, bothDelta.Dominance, precision: 5);
        Assert.Equal(onlyReproachDelta.Solidarity, bothDelta.Solidarity, precision: 5);
    }

    [Fact]
    public void FromOwnEmotion_PrideAlone_PreviousBehavior()
    {
        // При нулевой базовой атрибуции поведение прежнее: Pride ∈ Liking/Dominance
        // Positive и продолжает вносить вклад (побитово со времён этапа A).
        var prideOnly = EmotionVector.Zero.With(EmotionKind.Pride, 0.5f);

        var delta = SocialRelationRules.FromOwnEmotion(prideOnly);

        Assert.Equal(0.5f, delta.Liking, precision: 5);
        Assert.Equal(0.5f, delta.Dominance, precision: 5);
        Assert.Equal(0f, delta.Solidarity, precision: 5);
    }
}
