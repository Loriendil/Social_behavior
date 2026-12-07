using RelationshipCore;
using RelationshipCore.Dynamics;
using RelationshipCore.Groups;
using RelationshipCore.Learning;
using RelationshipCore.Persistence;
using RelationshipSimulator;

namespace RelationshipSimulator.Tests;

/// <summary>
/// UI-контракты S1/S2 (TASK_GLM_oconnor_synergy_ui_contracts.md): объективные
/// членства и косвенные отношения как исходная конфигурация переживают Reset и
/// replay графика; совместимые MembershipBelief входят в baseline replay из
/// табличной конфигурации (не только загруженного снапшота); RunResult.EventDiagnostics
/// — структурированная пошаговая диагностика фактически применённых событий без
/// повторных вызовов движка/источников. Три вида данных (объективное членство,
/// субъективное убеждение, социальное отношение) независимы.
/// </summary>
public class OConnorSynergyUiContractTests
{
    private const int Perceiver = 1, Agent = 2, Third = 3, Fourth = 4, Fifth = 5;
    private const int GroupA = 50, GroupB = 51;

    private static readonly ActionId Deed = new(10);
    private const int FortuneAction = 11;

    /// <summary>
    /// Базовая сессия: NPC 1–5 (или указанные), объекты-группы 50/51, опциональные
    /// конфиги нового контракта. Действие 10 — атрибуция/единица, действие 11 (effect −0.9) —
    /// событие с пациентом для косвенных Fortunes.
    /// </summary>
    private static SimulationSession CreateBase(
        IReadOnlyList<InitialRelationConfig>? initialRelations = null,
        IReadOnlyList<PraiseConfig>? praises = null,
        IReadOnlyList<ActionConfig>? actions = null,
        IReadOnlyList<ObjectiveMembershipConfig>? objectiveMemberships = null,
        IReadOnlyList<IndirectRelationConfig>? indirectRelations = null,
        IReadOnlyList<NpcRoleConfig>? npcRoles = null,
        IReadOnlyList<RoleExpectationConfig>? roleExpectations = null,
        IReadOnlyList<int>? objects = null,
        IReadOnlyList<NpcConfig>? npcs = null)
    {
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            npcs ?? new[]
            {
                new NpcConfig(Perceiver, 0f, 0f), new NpcConfig(Agent, 0f, 0f),
                new NpcConfig(Third, 0f, 0f), new NpcConfig(Fourth, 0f, 0f), new NpcConfig(Fifth, 0f, 0f),
            },
            actions ?? new[] { new ActionConfig(FortuneAction, -0.9f) },
            Array.Empty<AttitudeConfig>(),
            praises ?? Array.Empty<PraiseConfig>(),
            initialRelations ?? Array.Empty<InitialRelationConfig>(),
            objects: objects ?? new[] { GroupA, GroupB },
            npcRoles: npcRoles,
            roleExpectations: roleExpectations,
            objectiveMemberships: objectiveMemberships,
            indirectRelations: indirectRelations);
        return session;
    }

    private static EventRow Event(int perceiver, int agent, int action, int patient, float time, string? role = null) => new()
    {
        Kind = StepKind.Event,
        PerceiverId = perceiver,
        AgentId = agent,
        ActionId = action,
        PatientId = patient,
        Status = EventStatus.Occurred,
        Certainty = 1f,
        Time = time,
        ActiveAgentRole = role,
    };

    private static void AssertEmotionsEqual(EmotionVector expected, EmotionVector actual)
    {
        for (int i = 0; i < EmotionVector.Count; i++)
        {
            var kind = (EmotionKind)i;
            Assert.True(
                MathF.Abs(expected[kind] - actual[kind]) < 1e-5f,
                $"Компонента {kind}: {expected[kind]} != {actual[kind]}.");
        }
    }

    // ===================== §8.1–8.2: конфигурация переживает Reset/Replay =====================

    [Fact]
    public void ConfigScenario_ObjectiveGroup_Belief_IndirectRelation_SameAfterRunResetReplay()
    {
        // Объективная группа (конфиг) + субъективное убеждение (KnowMembership) +
        // косвенное отношение (конфиг): эмоции прогона, повторного reset-прогона и
        // replay-сетки из табличной конфигурации совпадают.
        var session = CreateBase(
            initialRelations: new[]
            {
                new InitialRelationConfig(Perceiver, Agent, 0f, 0f, 0f, 0.85f), // Solidarity → агент: u = 0.85
                new InitialRelationConfig(Perceiver, Third, 0.7f, 0f, 0f, 0f),   // L → кандидат 3
            },
            praises: new[] { new PraiseConfig(Perceiver, 10, 0.8f) },
            objectiveMemberships: new[] { new ObjectiveMembershipConfig(Perceiver, GroupA) },
            indirectRelations: new[] { new IndirectRelationConfig(Perceiver, Third, Fifth, 0.8f, 0f, 0f, 0f) });

        Assert.True(session.Engine.KnowMembership(Perceiver, Agent, GroupA, isMember: true, 1f, Perceiver, 0f));

        var rows = new[]
        {
            Event(Perceiver, Agent, 10, Perceiver, time: 1f),  // Pride = 0.8·0.85 = 0.68
            Event(Perceiver, Agent, FortuneAction, Fifth, time: 2f), // SorryFor от кандидата 3
        };

        var first = session.RunScenario(rows, reset: true);
        Assert.True(first.Success);
        var live = session.Engine.GetState(Perceiver).Emotions;
        Assert.Equal(0.6152894f, live[EmotionKind.Pride], precision: 5); // 0.68 после затухания за 1 такт
        Assert.Equal(0.770695f, live[EmotionKind.SorryFor], precision: 5);
        Assert.Equal(Third, session.Engine.GetState(Perceiver).CauseOf(EmotionKind.SorryFor));

        // Повторный reset-прогон: та же картина.
        var second = session.RunScenario(rows, reset: true);
        Assert.True(second.Success);
        AssertEmotionsEqual(live, session.Engine.GetState(Perceiver).Emotions);

        // Replay из табличной конфигурации: та же точка t=2 и точный Pride в t=1.
        var grid = session.SampleEmotions(3);
        var atOne = grid.Single(s => s.NpcId == Perceiver && s.Time == 1f);
        Assert.Equal(0.68f, atOne.Emotions[EmotionKind.Pride], precision: 5);
        var atTwo = grid.Single(s => s.NpcId == Perceiver && s.Time == 2f);
        AssertEmotionsEqual(live, atTwo.Emotions);
    }

    [Fact]
    public void Config_MultipleIndirectCandidates_And_ObjectiveGroups_StableAcrossResetReplay()
    {
        // Три косвенных кандидата, ЛЮБЯЩИХ пациента (bad event → d_other < 0): два
        // положительно оцениваемых перцепиентом → SorryFor; недолюбливаемый Fourth →
        // Schadenfreude (табл. 5.2: d_other < 0, позитивный канал). Две объективные
        // группы. Единица включается через агента Fifth — его отношение НЕ участвует
        // в кандидатах, поэтому дельты единицы не искажают L кандидатов.
        var session = CreateBase(
            initialRelations: new[]
            {
                new InitialRelationConfig(Perceiver, Agent, 0.3f, 0f, 0f, 0f),    // L(1→2)=0.3 — кандидат
                new InitialRelationConfig(Perceiver, Third, 0.3f, 0f, 0f, 0f),      // L(1→3)=0.3
                new InitialRelationConfig(Perceiver, Fourth, -0.7f, 0f, 0f, 0f),   // L(1→4)=−0.7
                new InitialRelationConfig(Perceiver, Fifth, 0f, 0f, 0f, 0.85f),    // Solidarity(1→5): u = 0.85
            },
            praises: new[] { new PraiseConfig(Perceiver, 10, 0.8f) },
            objectiveMemberships: new[]
            {
                new ObjectiveMembershipConfig(Perceiver, GroupA),
                new ObjectiveMembershipConfig(Perceiver, GroupB),
            },
            indirectRelations: new[]
            {
                new IndirectRelationConfig(Perceiver, Agent, Fifth, 0.9f, 0f, 0f, 0f),
                new IndirectRelationConfig(Perceiver, Third, Fifth, 0.6f, 0f, 0f, 0f),
                new IndirectRelationConfig(Perceiver, Fourth, Fifth, 0.8f, 0f, 0f, 0f),
            });

        Assert.True(session.Engine.KnowMembership(Perceiver, Fifth, GroupA, isMember: true, 1f, Perceiver, 0f));

        var rows = new[]
        {
            Event(Perceiver, Fifth, 10, Perceiver, time: 1f),
            Event(Perceiver, Agent, FortuneAction, Fifth, time: 2f),
        };

        Assert.True(session.RunScenario(rows, reset: true).Success);
        var live = session.Engine.GetState(Perceiver).Emotions;
        Assert.Equal(0.5196152f, live[EmotionKind.SorryFor], precision: 5);  // кандидат Agent: √(0.3·0.9)
        Assert.Equal(Agent, session.Engine.GetState(Perceiver).CauseOf(EmotionKind.SorryFor));
        Assert.Equal(0.7706943f, live[EmotionKind.Schadenfreude], precision: 5); // кандидат Fourth
        Assert.Equal(Fourth, session.Engine.GetState(Perceiver).CauseOf(EmotionKind.Schadenfreude));
        // Well-being следует симпатии: distress — от любимого кандидата Agent (0.3+0.9)/2;
        // недолюбливаемый Fourth даёт симметричный Joy (0.7+0.8485)/2.
        Assert.Equal(0.6f, live[EmotionKind.Distress], precision: 5);
        Assert.Equal(0.7742641f, live[EmotionKind.Joy], precision: 5);
        Assert.Equal(0.68f, live[EmotionKind.Pride] / MathF.Exp(-0.1f), precision: 4); // единица работала

        Assert.True(session.RunScenario(rows, reset: true).Success);
        AssertEmotionsEqual(live, session.Engine.GetState(Perceiver).Emotions);

        var grid = session.SampleEmotions(3);
        AssertEmotionsEqual(live, grid.Single(s => s.NpcId == Perceiver && s.Time == 2f).Emotions);
    }

    // ===================== §8.3–8.4: независимость и идемпотентность =====================

    private static int CountEdges(SimulationSession session, int ownerId, int fromId, int toId, Type relationshipType) =>
        session.Graph.GetEdges(session.Graph.GetNode(ownerId)!)
            .Count(e => e.From.EntityId == fromId && e.To.EntityId == toId && e.Relationship.GetType() == relationshipType);

    [Fact]
    public void ThreeDataKinds_Independent_NoCrossCreationOrRemoval()
    {
        var session = CreateBase();

        // Объективное членство: только прямое ребро у субъекта; убеждений и отношений не создаёт.
        session.SetObjectiveMembership(Perceiver, GroupA, isMember: true);
        Assert.Equal(1, CountEdges(session, Perceiver, Perceiver, GroupA, typeof(MemberRelationship)));
        Assert.Equal(0, CountEdges(session, Perceiver, Agent, Third, typeof(SocialRelation)));
        Assert.Empty(session.Engine.RumorsOf(Perceiver));

        // Субъективное убеждение: не создаёт объективного MEMBER у субъекта и отношений.
        Assert.True(session.Engine.KnowMembership(Third, Perceiver, GroupA, isMember: false, 1f, Third, 0f));
        Assert.Equal(0, CountEdges(session, Third, Third, GroupA, typeof(MemberRelationship)));
        Assert.Equal(0, CountEdges(session, Third, Perceiver, GroupA, typeof(SocialRelation)));

        // Косвенное отношение: живёт у владельца; прямого отношения from → to не создаёт.
        session.SetIndirectRelation(Perceiver, Agent, Third, new SocialRelation(0.8f, 0f, 0f, 0f));
        Assert.Equal(1, CountEdges(session, Perceiver, Agent, Third, typeof(SocialRelation)));
        Assert.Equal(0, CountEdges(session, Agent, Agent, Third, typeof(SocialRelation)));

        // Убеждение и отношение на одном адресе: RemoveIndirectRelation убирает строго SocialRelation.
        Assert.True(session.Engine.KnowMembership(Perceiver, Agent, Third, isMember: true, 1f, Perceiver, 0f));
        Assert.True(session.RemoveIndirectRelation(Perceiver, Agent, Third));
        Assert.Equal(0, CountEdges(session, Perceiver, Agent, Third, typeof(SocialRelation)));
        Assert.Equal(1, CountEdges(session, Perceiver, Agent, Third, typeof(MembershipBelief)));

        // Снятие объективного членства не трогает чужое убеждение о субъекте.
        Assert.True(session.Engine.KnowMembership(Agent, Perceiver, GroupA, true, 1f, Agent, 0f));
        session.SetObjectiveMembership(Perceiver, GroupA, isMember: false);
        Assert.Equal(0, CountEdges(session, Perceiver, Perceiver, GroupA, typeof(MemberRelationship)));
        Assert.Equal(1, CountEdges(session, Agent, Perceiver, GroupA, typeof(MembershipBelief)));
        Assert.Single(session.Engine.RumorsOf(Agent));
    }

    [Fact]
    public void Upserts_Idempotent_RemoveIsStrictlyAddressed()
    {
        var session = CreateBase();

        session.SetObjectiveMembership(Perceiver, GroupA, isMember: true);
        session.SetObjectiveMembership(Perceiver, GroupA, isMember: true); // идемпотентный повтор
        Assert.Equal(1, CountEdges(session, Perceiver, Perceiver, GroupA, typeof(MemberRelationship)));

        session.SetObjectiveMembership(Perceiver, GroupA, isMember: false); // снятие
        session.SetObjectiveMembership(Perceiver, GroupA, isMember: false); // идемпотентный no-op
        Assert.Equal(0, CountEdges(session, Perceiver, Perceiver, GroupA, typeof(MemberRelationship)));

        var first = new SocialRelation(0.8f, 0f, 0f, 0f);
        var second = new SocialRelation(-0.5f, 0f, 0.1f, 0f);
        session.SetIndirectRelation(Perceiver, Agent, Third, first);
        session.SetIndirectRelation(Perceiver, Agent, Third, second); // upsert, не дубль
        Assert.Equal(1, CountEdges(session, Perceiver, Agent, Third, typeof(SocialRelation)));
        var stored = (SocialRelation)session.Graph
            .GetNodeEdge(session.Graph.GetNode(Perceiver)!, session.Graph.GetNode(Agent)!, session.Graph.GetNode(Third)!, typeof(SocialRelation))!
            .Relationship;
        Assert.Equal(-0.5f, stored.Liking, precision: 5);

        // Reset воспроизводит единственное ребро с последними значениями.
        session.RunScenario(Array.Empty<EventRow>(), reset: true);
        Assert.Equal(1, CountEdges(session, Perceiver, Agent, Third, typeof(SocialRelation)));
        stored = (SocialRelation)session.Graph
            .GetNodeEdge(session.Graph.GetNode(Perceiver)!, session.Graph.GetNode(Agent)!, session.Graph.GetNode(Third)!, typeof(SocialRelation))!
            .Relationship;
        Assert.Equal(-0.5f, stored.Liking, precision: 5);

        // После Reset ребро восстановлено из конфига: удаление возвращает true, повтор — false.
        Assert.True(session.RemoveIndirectRelation(Perceiver, Agent, Third));
        Assert.False(session.RemoveIndirectRelation(Perceiver, Agent, Third));
        // И конфиг теперь чист — следующий Reset не воскрешает удалённое.
        session.RunScenario(Array.Empty<EventRow>(), reset: true);
        Assert.Equal(0, CountEdges(session, Perceiver, Agent, Third, typeof(SocialRelation)));
    }

    [Fact]
    public void Reset_ReproducesEditedState_NotOriginal()
    {
        // Конфиг задаёт положительное косвенное отношение («Agent любит Third»); живое
        // редактирование меняет его на отрицательное и добавляет членство — Reset и
        // replay обязаны воспроизводить редактированное состояние. Событие (плохое для
        // Third) при исходном конфиге давало бы Schadenfreude у недолюбливающего Agent
        // перцепиента; при редактированном (Agent тоже не любит Third — событие ему
        // выгодно) возникает Resentment — смена типа эмоции различает конфиги.
        var session = CreateBase(
            initialRelations: new[] { new InitialRelationConfig(Perceiver, Agent, -0.7f, 0f, 0f, 0f) },
            indirectRelations: new[] { new IndirectRelationConfig(Perceiver, Agent, Third, 0.8f, 0f, 0f, 0f) });

        session.SetIndirectRelation(Perceiver, Agent, Third, new SocialRelation(-0.5f, 0f, 0f, 0f));
        session.SetObjectiveMembership(Fifth, GroupB, isMember: true);

        session.RunScenario(Array.Empty<EventRow>(), reset: true);
        var stored = (SocialRelation)session.Graph
            .GetNodeEdge(session.Graph.GetNode(Perceiver)!, session.Graph.GetNode(Agent)!, session.Graph.GetNode(Third)!, typeof(SocialRelation))!
            .Relationship;
        Assert.Equal(-0.5f, stored.Liking, precision: 5);
        Assert.Equal(1, CountEdges(session, Fifth, Fifth, GroupB, typeof(MemberRelationship)));

        // Событие, зависящее от редактированного отношения (пациент Third, кандидат Agent):
        // d_other(Agent) = +√(0.5·0.9) — событие ВЫГОДНО недолюбливаемому перцепиентом
        // кандидату → Resentment (табл. 5.2: негатив при d_other > 0 — resentment).
        var rows = new[] { Event(Perceiver, Fourth, FortuneAction, Third, 1f) };
        Assert.True(session.RunScenario(rows, reset: true).Success);
        var live = session.Engine.GetState(Perceiver).Emotions;
        Assert.Equal(0.685254f, live[EmotionKind.Resentment], precision: 4);
        Assert.Equal(0f, live[EmotionKind.SorryFor]);
        Assert.Equal(0f, live[EmotionKind.Schadenfreude]);

        // Replay из конфигурации воспроизводит редактированное отношение — та же картина.
        var grid = session.SampleEmotions(2);
        var atOne = grid.Single(s => s.NpcId == Perceiver && s.Time == 1f);
        AssertEmotionsEqual(live, atOne.Emotions);
    }

    // ===================== §8.5–8.7: удаление узлов и валидация =====================

    [Fact]
    public void RemoveNpc_CleansAllConfigReferences_NoResurrection()
    {
        var session = CreateBase();
        // Удалённый Agent участвует во всех пяти ролях новых конфигов…
        session.SetObjectiveMembership(Agent, GroupA, isMember: true);        // субъект
        session.SetObjectiveMembership(Perceiver, Agent, isMember: true);     // группа
        session.SetIndirectRelation(Agent, Third, Fifth, new SocialRelation(0.5f, 0f, 0f, 0f)); // владелец
        session.SetIndirectRelation(Perceiver, Agent, Third, new SocialRelation(0.5f, 0f, 0f, 0f)); // from
        session.SetIndirectRelation(Perceiver, Third, Agent, new SocialRelation(0.5f, 0f, 0f, 0f)); // to
        // …и во всех четырёх ролях baseline убеждений (владелец/субъект/группа/источник).
        Assert.True(session.Engine.KnowMembership(Agent, Third, GroupA, true, 1f, Agent, 0f));       // владелец
        Assert.True(session.Engine.KnowMembership(Perceiver, Agent, GroupA, true, 1f, Perceiver, 0f)); // субъект
        Assert.True(session.Engine.KnowMembership(Perceiver, Third, Agent, true, 1f, Perceiver, 0f));  // группа
        Assert.True(session.Engine.KnowMembership(Perceiver, Third, GroupA, true, 1f, Agent, 0f));     // источник

        // Фиксируем в baseline reset'ом.
        session.RunScenario(Array.Empty<EventRow>(), reset: true);
        // У владельца 1 — три записи (субъект, группа и источник удалённого ещё живы).
        Assert.Equal(3, session.Engine.RumorsOf(Perceiver).Count);

        Assert.True(session.RemoveNpc(Agent));

        Assert.False(session.Engine.TryGetState(Agent, out _));
        Assert.Null(session.Graph.GetNode(Agent));
        // Reset не воскрешает ничего из удалённого.
        session.RunScenario(Array.Empty<EventRow>(), reset: true);
        Assert.Null(session.Graph.GetNode(Agent));
        Assert.Equal(0, CountEdges(session, Perceiver, Perceiver, Agent, typeof(MemberRelationship)));
        Assert.Empty(session.Engine.RumorsOf(Perceiver)); // все три записи baseline касались удалённого
        Assert.Empty(session.Engine.RumorsOf(Third));
    }

    [Fact]
    public void RemoveObject_CleansAllConfigReferences_NoResurrection()
    {
        var session = CreateBase();
        session.SetObjectiveMembership(Perceiver, GroupA, isMember: true);   // группа = GroupA
        session.SetIndirectRelation(Perceiver, Third, GroupA, new SocialRelation(0.5f, 0f, 0f, 0f)); // to = GroupA
        Assert.True(session.Engine.KnowMembership(Perceiver, Third, GroupA, true, 1f, Perceiver, 0f)); // группа
        session.RunScenario(Array.Empty<EventRow>(), reset: true);
        Assert.Single(session.Engine.RumorsOf(Perceiver));

        Assert.True(session.RemoveObject(GroupA));

        Assert.Null(session.Graph.GetNode(GroupA));
        session.RunScenario(Array.Empty<EventRow>(), reset: true);
        Assert.Null(session.Graph.GetNode(GroupA));
        Assert.Equal(0, CountEdges(session, Perceiver, Perceiver, GroupA, typeof(MemberRelationship)));
        Assert.Equal(0, CountEdges(session, Perceiver, Third, GroupA, typeof(SocialRelation)));
        Assert.Empty(session.Engine.RumorsOf(Perceiver));
    }

    [Fact]
    public void Validation_RejectsBadNewLists_StateIntact()
    {
        // Живое состояние, которое обязано пережить неудачные reset-попытки.
        var session = CreateBase(
            initialRelations: new[] { new InitialRelationConfig(Perceiver, Agent, 0.6f, 0f, 0f, 0f) },
            praises: new[] { new PraiseConfig(Perceiver, 10, -0.6f) });
        Assert.True(session.RunScenario(new[] { Event(Perceiver, Agent, 10, Perceiver, 1f) }, reset: true).Success);
        var engineBefore = session.Engine;
        var graphBefore = session.Graph;
        var emotionsBefore = session.Engine.GetState(Perceiver).Emotions;

        // Неизвестный узел — InvalidOperationException с типом записи, индексом и полем.
        var exNode = Assert.Throws<InvalidOperationException>(() => session.ResetPreservingConfig(
            new[] { new NpcConfig(Perceiver, 0f, 0f) },
            Array.Empty<ActionConfig>(), Array.Empty<AttitudeConfig>(), Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objects: new[] { GroupA },
            objectiveMemberships: new[] { new ObjectiveMembershipConfig(Perceiver, GroupA), new ObjectiveMembershipConfig(Perceiver, 999) }));
        Assert.Contains("ObjectiveMemberships[1]", exNode.Message);
        Assert.Contains("GroupId=999", exNode.Message);

        var exFrom = Assert.Throws<InvalidOperationException>(() => session.ResetPreservingConfig(
            new[] { new NpcConfig(Perceiver, 0f, 0f), new NpcConfig(Agent, 0f, 0f) },
            Array.Empty<ActionConfig>(), Array.Empty<AttitudeConfig>(), Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            indirectRelations: new[] { new IndirectRelationConfig(Perceiver, Agent, 777, 0.5f, 0f, 0f, 0f) }));
        Assert.Contains("IndirectRelations[0]", exFrom.Message);
        Assert.Contains("ToId=777", exFrom.Message);

        // Служебные id — ArgumentException.
        var exSpecial = Assert.Throws<ArgumentException>(() => session.ResetPreservingConfig(
            new[] { new NpcConfig(Perceiver, 0f, 0f) },
            Array.Empty<ActionConfig>(), Array.Empty<AttitudeConfig>(), Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objectiveMemberships: new[] { new ObjectiveMembershipConfig(GameEvent.NoAgent, GroupA) }));
        Assert.Contains("ObjectiveMemberships[0]", exSpecial.Message);
        Assert.Contains("NoAgent", exSpecial.Message);

        Assert.Throws<ArgumentException>(() => session.ResetPreservingConfig(
            new[] { new NpcConfig(Perceiver, 0f, 0f), new NpcConfig(Agent, 0f, 0f) },
            Array.Empty<ActionConfig>(), Array.Empty<AttitudeConfig>(), Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            indirectRelations: new[] { new IndirectRelationConfig(Agent, Agent, Third, 0.5f, 0f, 0f, 0f) }));

        // Нефинитные значения — конструктор SocialRelation (ArgumentOutOfRangeException).
        Assert.Throws<ArgumentOutOfRangeException>(() => session.ResetPreservingConfig(
            new[] { new NpcConfig(Perceiver, 0f, 0f), new NpcConfig(Agent, 0f, 0f), new NpcConfig(Third, 0f, 0f) },
            Array.Empty<ActionConfig>(), Array.Empty<AttitudeConfig>(), Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            indirectRelations: new[] { new IndirectRelationConfig(Perceiver, Agent, Third, float.NaN, 0f, 0f, 0f) }));

        // Живые методы: те же правила, адресованные сообщениям.
        Assert.Throws<InvalidOperationException>(() => session.SetObjectiveMembership(999, GroupA, isMember: true));
        Assert.Throws<ArgumentException>(() => session.SetObjectiveMembership(Perceiver, GameEvent.UnknownAgent, isMember: true));
        Assert.Throws<ArgumentNullException>(() => session.SetIndirectRelation(Perceiver, Agent, Third, null!));
        Assert.Throws<InvalidOperationException>(() => session.SetIndirectRelation(Perceiver, Agent, 999, new SocialRelation(0.5f, 0f, 0f, 0f)));
        Assert.Throws<ArgumentException>(() => session.SetIndirectRelation(Agent, Agent, Third, new SocialRelation(0.5f, 0f, 0f, 0f)));
        Assert.Throws<InvalidOperationException>(() => session.RemoveIndirectRelation(Perceiver, Agent, 999));

        // Ни одна неудачная попытка не заменила состояние сессии.
        Assert.Same(engineBefore, session.Engine);
        Assert.Same(graphBefore, session.Graph);
        AssertEmotionsEqual(emotionsBefore, session.Engine.GetState(Perceiver).Emotions);
    }

    [Fact]
    public void OldResetCall_WithoutNewArguments_StillWorks()
    {
        // Прежние вызовы (без двух последних аргументов) компилируются и ведут себя
        // как раньше: роли/ожидания S2 продолжают работать.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(Perceiver, 0f, 0f), new NpcConfig(Agent, 0f, 0f) },
            new[] { new ActionConfig(10, 0f) },
            Array.Empty<AttitudeConfig>(),
            new[] { new PraiseConfig(Perceiver, 10, -0.6f) },
            Array.Empty<InitialRelationConfig>(),
            npcRoles: new[] { new NpcRoleConfig(Agent, "police") },
            roleExpectations: new[] { new RoleExpectationConfig("police", 10, -0.8f) });

        Assert.True(session.RunScenario(new[] { Event(Perceiver, Agent, 10, Perceiver, 1f) }, reset: true).Success);
        Assert.Equal(0.76f, session.Engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    // ===================== §5.4: baseline MembershipBelief для replay из конфигурации =====================

    [Fact]
    public void ReplayFromConfig_KeepsResetBaselineMembershipBelief()
    {
        // Дефект §5.4: ResetPreservingConfig перезасеивает совместимые убеждения в живой
        // движок, но replay из табличной конфигурации (BuildEngineFromConfig) их не
        // восстанавливал — Pride единицы пропадал из графика. Regression-страж: Pride в
        // живом прогоне и в replay-сетке из конфигурации совпадает.
        var session = CreateBase(
            initialRelations: new[] { new InitialRelationConfig(Perceiver, Agent, 0f, 0f, 0f, 0.85f) },
            praises: new[] { new PraiseConfig(Perceiver, 10, 0.8f) },
            objectiveMemberships: new[] { new ObjectiveMembershipConfig(Perceiver, GroupA) },
            npcs: new[] { new NpcConfig(Perceiver, 0f, 0f), new NpcConfig(Agent, 0f, 0f) });

        Assert.True(session.Engine.KnowMembership(Perceiver, Agent, GroupA, isMember: true, 1f, Perceiver, 0f));

        var rows = new[] { Event(Perceiver, Agent, 10, Perceiver, 1f) };
        Assert.True(session.RunScenario(rows, reset: true).Success);

        // Живой прогон: единица активна (субъективное членство пережило reset).
        Assert.Equal(0.68f, session.Engine.GetState(Perceiver).Emotions[EmotionKind.Pride], precision: 5);

        // Replay из табличной конфигурации: тот же Pride — baseline убеждений
        // перезасеивается в локальный replay-движок.
        var grid = session.SampleEmotions(2);
        var atOne = grid.Single(s => s.NpcId == Perceiver && s.Time == 1f);
        Assert.Equal(0.68f, atOne.Emotions[EmotionKind.Pride], precision: 5);
    }

    // ===================== §8.9–8.14: структурированная диагностика =====================

    [Fact]
    public void EventDiagnostics_SourceIndexes_BeforeSortAndSkip_OnlyAppliedEvents()
    {
        var session = CreateBase(
            praises: new[] { new PraiseConfig(Perceiver, 10, -0.6f) });

        var rows = new EventRow[]
        {
            Event(Perceiver, Agent, 10, Perceiver, time: 1f), // 0 — применён вторым (t=1)
            new EventRow { Kind = StepKind.InformationTransfer, PerceiverId = Perceiver, PatientId = Agent, Certainty = 0.5f, Time = 1f }, // 1 — не Event
            Event(Perceiver, Agent, 10, Perceiver, time: 0f), // 2 — применён первым (t=0)
            new EventRow { Kind = StepKind.Observation, PerceiverId = Perceiver, PatientId = Agent, Time = 1f }, // 3 — не Event
        };

        var result = session.RunScenario(rows, reset: true);

        Assert.True(result.Success);
        // Индексы исходного списка ДО сортировки: t=0 (строка 2), затем t=1 (строка 0).
        Assert.Equal(new[] { 2, 0 }, result.EventDiagnostics.Select(d => d.SourceIndex).ToArray());
        Assert.Equal(new[] { 0f, 1f }, result.EventDiagnostics.Select(d => d.Time).ToArray());
        Assert.All(result.EventDiagnostics, d => Assert.Equal(Perceiver, d.PerceiverId));
        Assert.All(result.EventDiagnostics, d => Assert.Equal(Agent, d.AgentId));
        Assert.All(result.EventDiagnostics, d => Assert.Equal(10, d.ActionId));
    }

    [Fact]
    public void EventDiagnostics_Continue_SkippedPrefixExcluded_IndexesFromFullList()
    {
        var session = CreateBase(
            praises: new[] { new PraiseConfig(Perceiver, 10, -0.6f) });

        var firstRows = new[] { Event(Perceiver, Agent, 10, Perceiver, 0f), Event(Perceiver, Agent, 10, Perceiver, 1f) };
        Assert.True(session.RunScenario(firstRows, reset: true).Success);

        // Полный список: первые две строки уже применены — применяются только новые
        // с их ИСХОДНЫМИ индексами в полном списке (2 и 3).
        var fullRows = new[]
        {
            Event(Perceiver, Agent, 10, Perceiver, 0f),
            Event(Perceiver, Agent, 10, Perceiver, 1f),
            Event(Perceiver, Agent, 10, Perceiver, 2f),
            Event(Perceiver, Agent, 10, Perceiver, 3f),
        };
        var result = session.RunScenario(fullRows, reset: false);

        Assert.True(result.Success);
        Assert.Equal(2, result.SkippedCount);
        Assert.Equal(new[] { 2, 3 }, result.EventDiagnostics.Select(d => d.SourceIndex).ToArray());
        Assert.Equal(new[] { 2f, 3f }, result.EventDiagnostics.Select(d => d.Time).ToArray());
    }

    [Fact]
    public void EventDiagnostics_Potential_MatchesGateDiagnostics_EmotionsAfter_RoleTrace()
    {
        // Три события: A2-модулированный подпороговый (gate-строка несёт тот же потенциал),
        // явная роль (Explicit), NoAgent (None, IsApplied=false).
        var session = CreateBase(
            praises: new[]
            {
                new PraiseConfig(Perceiver, 10, -0.35f), // событие 1: демпфирование до 0.175
                new PraiseConfig(Perceiver, 12, -0.6f),  // событие 2: усиление до 0.76
            },
            npcRoles: new[] { new NpcRoleConfig(Agent, "police") },
            roleExpectations: new[]
            {
                new RoleExpectationConfig("police", 10, 1f),     // A2: e=+1 → 0.175 < порога
                new RoleExpectationConfig("priest", 12, -0.8f),  // явная роль: e=−0.8 → 0.76
            });

        var rows = new[]
        {
            Event(Perceiver, Agent, 10, Perceiver, 1f),                                 // A2
            Event(Perceiver, Agent, 12, Perceiver, 2f, role: "priest"),                 // Explicit
            Event(Perceiver, GameEvent.NoAgent, 12, Perceiver, 3f, role: "police"),    // NoAgent → None
        };

        var result = session.RunScenario(rows, reset: true);
        Assert.True(result.Success);
        Assert.Equal(3, result.EventDiagnostics.Count);

        // (1) A2-подпороговый: потенциал тот же, что в gate-строке текстовой диагностики.
        var first = result.EventDiagnostics[0];
        Assert.Equal(0.175f, first.Potential[EmotionKind.Reproach], precision: 5);
        Assert.Contains(result.Diagnostics, d => d.Contains("Reproach 0.17"));
        Assert.Equal("police", first.RoleTrace.SelectedRole);
        Assert.Equal(RoleExpectationOrigin.A2, first.RoleTrace.Origin);
        Assert.Equal(1f, first.RoleTrace.Expectedness, precision: 5);
        Assert.Equal(0.35f, first.RoleTrace.BaseAttribution, precision: 5);
        Assert.Equal(0.175f, first.RoleTrace.ModulatedAttribution, precision: 5);
        Assert.True(first.RoleTrace.IsApplied);
        Assert.Equal(0f, first.EmotionsAfter[EmotionKind.Reproach]); // подпороговый не пережит

        // (2) Явная роль: возникший Reproach совпадает с состоянием после шага.
        var second = result.EventDiagnostics[1];
        Assert.Equal(RoleExpectationOrigin.Explicit, second.RoleTrace.Origin);
        Assert.Equal("priest", second.RoleTrace.SelectedRole);
        Assert.Equal(-0.8f, second.RoleTrace.Expectedness, precision: 5);
        Assert.Equal(0.76f, second.Potential[EmotionKind.Reproach], precision: 5);
        Assert.Equal(0.76f, second.EmotionsAfter[EmotionKind.Reproach], precision: 5);

        // (3) NoAgent: трассировка None, модуляция не применялась.
        var third = result.EventDiagnostics[2];
        Assert.Equal(RoleExpectationOrigin.None, third.RoleTrace.Origin);
        Assert.Null(third.RoleTrace.SelectedRole);
        Assert.False(third.RoleTrace.IsApplied);
        Assert.Equal(0f, third.RoleTrace.ModulatedAttribution);

        // EmotionsAfter последнего шага покомпонентно равен живому состоянию сессии.
        AssertEmotionsEqual(
            session.Engine.GetState(Perceiver).Emotions,
            result.EventDiagnostics[^1].EmotionsAfter);
    }

    private sealed class CountingRoleSource : IRoleExpectationSource
    {
        public int Calls { get; private set; }

        public float GetExpectedness(int perceiverId, string role, ActionId action)
        {
            Calls++;
            return -0.8f;
        }
    }

    [Fact]
    public void EventDiagnostics_ReadingAddsNoSourceCalls()
    {
        var source = new CountingRoleSource();
        var session = CreateBase(
            praises: new[] { new PraiseConfig(Perceiver, 10, -0.6f) },
            npcRoles: new[] { new NpcRoleConfig(Agent, "police") });
        session.CustomRoleExpectationSource = source;

        var rows = new[] { Event(Perceiver, Agent, 10, Perceiver, 1f), Event(Perceiver, Agent, 10, Perceiver, 2f) };
        var result = session.RunScenario(rows, reset: true);

        Assert.True(result.Success);
        Assert.Equal(2, source.Calls); // один проход A2 на событие

        // Полное чтение DTO и всех свойств не добавляет вызовов источника.
        foreach (var dto in result.EventDiagnostics)
        {
            _ = dto.SourceIndex;
            _ = dto.PerceiverId;
            _ = dto.AgentId;
            _ = dto.ActionId;
            _ = dto.PatientId;
            _ = dto.Time;
            for (int i = 0; i < EmotionVector.Count; i++)
            {
                var kind = (EmotionKind)i;
                _ = dto.Potential[kind];
                _ = dto.EmotionsAfter[kind];
            }

            _ = dto.RoleTrace.SelectedRole;
            _ = dto.RoleTrace.Origin;
            _ = dto.RoleTrace.Expectedness;
            _ = dto.RoleTrace.BaseAttribution;
            _ = dto.RoleTrace.ModulatedAttribution;
            _ = dto.RoleTrace.IsApplied;
        }

        Assert.Equal(2, source.Calls);
    }

    private sealed class ThrowingOnSecondCallRoleSource : IRoleExpectationSource
    {
        private int _calls;

        public float GetExpectedness(int perceiverId, string role, ActionId action) =>
            ++_calls == 1 ? -0.8f : float.NaN;
    }

    [Fact]
    public void EventDiagnostics_MidRunError_EmptyAndAtomic()
    {
        var source = new ThrowingOnSecondCallRoleSource();
        var session = CreateBase(
            praises: new[] { new PraiseConfig(Perceiver, 10, -0.6f) },
            npcRoles: new[] { new NpcRoleConfig(Agent, "police") });
        session.CustomRoleExpectationSource = source;

        // Первый шаг живого прогона проходит, второй падает в валидации ожидаемости.
        Assert.True(session.RunScenario(new[] { Event(Perceiver, Agent, 10, Perceiver, 1f) }, reset: true).Success);
        var engineBefore = session.Engine;
        var emotionsBefore = session.Engine.GetState(Perceiver).Emotions;

        var result = session.RunScenario(
            new[] { Event(Perceiver, Agent, 10, Perceiver, 2f), Event(Perceiver, Agent, 10, Perceiver, 3f) },
            reset: false);

        // Ошибка: частичные записи НЕ публикуются, состояние не тронуто.
        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.Empty(result.EventDiagnostics);
        Assert.Same(engineBefore, session.Engine);
        AssertEmotionsEqual(emotionsBefore, session.Engine.GetState(Perceiver).Emotions);
    }

    [Fact]
    public void EventDiagnostics_ValidationError_EmptyList()
    {
        var session = CreateBase();
        var badRow = Event(Perceiver, Agent, 10, Perceiver, 1f);
        badRow.Time = -1f; // ValidateEvents отклоняет до рабочего прогона

        var result = session.RunScenario(new[] { badRow }, reset: false);

        Assert.False(result.Success);
        Assert.Empty(result.EventDiagnostics);
    }

    [Fact]
    public void EventDiagnostics_EmptyNonEventAndFullySkippedScenarios_EmptyNotNullList()
    {
        var session = CreateBase(praises: new[] { new PraiseConfig(Perceiver, 10, -0.6f) });

        // Пустой сценарий.
        var empty = session.RunScenario(Array.Empty<EventRow>(), reset: true);
        Assert.True(empty.Success);
        Assert.NotNull(empty.EventDiagnostics);
        Assert.Empty(empty.EventDiagnostics);
        Assert.Equal(0, empty.SkippedCount);
        Assert.Empty(empty.Diagnostics);

        // Только не-Event шаги.
        var nonEvent = session.RunScenario(
            new[]
            {
                new EventRow { Kind = StepKind.InformationTransfer, PerceiverId = Perceiver, PatientId = Agent, Certainty = 0.5f, Time = 1f },
                new EventRow { Kind = StepKind.Observation, PerceiverId = Perceiver, PatientId = Agent, Time = 1f },
            },
            reset: false);
        Assert.True(nonEvent.Success);
        Assert.Empty(nonEvent.EventDiagnostics);

        // Полностью пропущенный префикс — на чистой сессии (предыдущие прогоны
        // накапливают _lastEvents, влияя на длину распознанного префикса).
        var skippedSession = CreateBase(praises: new[] { new PraiseConfig(Perceiver, 10, -0.6f) });
        var rows = new[] { Event(Perceiver, Agent, 10, Perceiver, 1f) };
        Assert.True(skippedSession.RunScenario(rows, reset: true).Success);
        var skipped = skippedSession.RunScenario(rows, reset: false);
        Assert.True(skipped.Success);
        Assert.Equal(1, skipped.SkippedCount);
        Assert.Empty(skipped.EventDiagnostics);
    }
}
