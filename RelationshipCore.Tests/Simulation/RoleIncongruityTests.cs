using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Groups;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Подэтап S2 «Роли и Incongruity» (TASK_GLM_role_incongruity_s2.md §6, ADR-021): двусторонняя
/// ролевая модуляция Attribution (IncongruityBoostWeight = 0.5, CongruityDamping = 0.5 [П]),
/// явная ActiveAgentRole (Origin = Explicit) и автоматический перебор A2 по ролям агента,
/// единая нормализация внешних значений (B2), граница NoAgent и слуховой путь. Числа
/// контрольных сценариев выведены из формул спецификации, не подогнаны под код.
/// Контексты OCC-2e: ролевые стандарты (гл. 3, с. 57), incongruity и выбор роли
/// (гл. 4, с. 93–94), субъективность наблюдателя (гл. 5, с. 113–114), ослабление при
/// ожидаемости (гл. 7, с. 161), характ. 7.1–7.4 (гл. 7, с. 157–167).
/// </summary>
public class RoleIncongruityTests
{
    private const int Perceiver = 1, Agent = 2, Patient = 3;

    private static SocialDynamicsEngine CreateEngine(ActionId action, float effect, params int[] npcIds)
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(action, effect);
        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in npcIds.Length > 0 ? npcIds : new[] { Perceiver, Agent, Patient })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        return engine;
    }

    /// <summary>Внешний источник ожиданий-заглушка: значение задаётся функцией; запоминает все вызовы.</summary>
    private sealed class FuncRoleSource : IRoleExpectationSource
    {
        private readonly Func<int, string, ActionId, float> _get;

        public FuncRoleSource(Func<int, string, ActionId, float> get) => _get = get;

        public List<(int PerceiverId, string Role)> Calls { get; } = new();

        public float GetExpectedness(int perceiverId, string role, ActionId action)
        {
            Calls.Add((perceiverId, role));
            return _get(perceiverId, role, action);
        }
    }

    // ===================== Сценарии §6 (все десять) =====================

    [Fact]
    public void Scenario1_PoliceStole_BoostsReproachAndAnger()
    {
        // Полицейский украл (гл. 4 с. 93 / гл. 7 с. 167): e = −0.8, praise = −0.6 →
        // p_mod = NoisyOr(0.6, 0.5·0.8) = 0.76 → Reproach = 0.76; Distress = avg(0.5, 0.9) = 0.70;
        // Anger = NoisyOr(0.76, 0.70) = 0.928. A2 находит роль «police» у агента.
        var steal = new ActionId(1);
        var engine = CreateEngine(steal, -0.9f);
        engine.GetState(Perceiver).Appraisal.SetAttitude(Perceiver, 0.5f);
        engine.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);
        engine.GetState(Agent).AddRole("police");
        engine.RoleExpectations.SetExpectedness("police", steal, -0.8f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Agent, steal, Perceiver), 0f,
            EventAppraisalOverride.None, out var potential, out var trace);

        Assert.True(trace.IsApplied);
        Assert.Equal("police", trace.SelectedRole);
        Assert.Equal(RoleExpectationOrigin.A2, trace.Origin);
        Assert.Equal(-0.8f, trace.Expectedness, precision: 5);
        Assert.Equal(0.6f, trace.BaseAttribution, precision: 5);
        Assert.Equal(0.76f, trace.ModulatedAttribution, precision: 5);
        Assert.Equal(0.76f, potential[EmotionKind.Reproach], precision: 5);

        var emotions = engine.GetState(Perceiver).Emotions;
        Assert.Equal(0.76f, emotions[EmotionKind.Reproach], precision: 5);
        Assert.Equal(0.70f, emotions[EmotionKind.Distress], precision: 5);
        Assert.Equal(0.928f, emotions[EmotionKind.Anger], precision: 5);
    }

    [Fact]
    public void Scenario2_FrailSeniorSavedChild_BoostsAdmiration()
    {
        // Хрупкий старик спас ребёнка (гл. 4 с. 93): e = −1, praise = +0.7 →
        // p_mod = NoisyOr(0.7, 0.5) = 0.85 → Admiration = 0.85.
        var save = new ActionId(1);
        var engine = CreateEngine(save, 0.6f);
        engine.GetState(Perceiver).Appraisal.SetPraise(save, 0.7f);
        engine.GetState(Agent).AddRole("frail_senior");
        engine.RoleExpectations.SetExpectedness("frail_senior", save, -1f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Agent, save, Patient), 0f,
            EventAppraisalOverride.None, out _, out var trace);

        Assert.Equal("frail_senior", trace.SelectedRole);
        Assert.Equal(RoleExpectationOrigin.A2, trace.Origin);
        Assert.Equal(-1f, trace.Expectedness, precision: 5);
        Assert.Equal(0.85f, trace.ModulatedAttribution, precision: 5);

        var emotions = engine.GetState(Perceiver).Emotions;
        Assert.Equal(0.85f, emotions[EmotionKind.Admiration], precision: 5);
    }

    [Fact]
    public void Scenario3_PriestMinorMisdeed_BreaksThreshold()
    {
        // Священник, мелкий проступок (гл. 4 с. 94): praise = −0.15 один ниже порога 0.2,
        // но e = −1 → p_mod = NoisyOr(0.15, 0.5) = 0.575 — порог пробит, Reproach переживается.
        var transgress = new ActionId(1);
        var engine = CreateEngine(transgress, 0f);
        engine.GetState(Perceiver).Appraisal.SetPraise(transgress, -0.15f);
        engine.GetState(Agent).AddRole("priest");
        engine.RoleExpectations.SetExpectedness("priest", transgress, -1f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Agent, transgress, Patient), 0f,
            EventAppraisalOverride.None, out _, out _);

        Assert.Equal(0.575f, engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    [Fact]
    public void Scenario4_BoxerOnRing_CongruityKeepsSubthreshold()
    {
        // Боксёр на ринге (гл. 4 с. 94): явная «boxer», e = +1 → p_mod = 0.35·(1 − 0.5) = 0.175 —
        // ниже порога 0.2, Reproach не переживается (норма на ринге).
        var punch = new ActionId(1);
        var engine = CreateEngine(punch, 0f);
        engine.GetState(Perceiver).Appraisal.SetPraise(punch, -0.35f);
        engine.GetState(Agent).AddRole("father");
        engine.GetState(Agent).AddRole("boxer");
        engine.RoleExpectations.SetExpectedness("boxer", punch, 1f);
        engine.RoleExpectations.SetExpectedness("father", punch, -0.9f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Agent, punch, Patient), 0f,
            new EventAppraisalOverride(activeAgentRole: "boxer"), out var potential, out var trace);

        Assert.Equal("boxer", trace.SelectedRole);
        Assert.Equal(RoleExpectationOrigin.Explicit, trace.Origin);
        Assert.Equal(1f, trace.Expectedness, precision: 5);
        Assert.Equal(0.175f, trace.ModulatedAttribution, precision: 5);
        Assert.Equal(0.175f, potential[EmotionKind.Reproach], precision: 5);
        Assert.Equal(0f, engine.GetState(Perceiver).Emotions[EmotionKind.Reproach]);
    }

    [Fact]
    public void Scenario5_BoxerAtHome_IncongruityBoostsReproach()
    {
        // Боксёр дома: та же пара ролей, но контекст — «father», e = −0.9 →
        // p_mod = NoisyOr(0.6, 0.45) = 0.78 → Reproach = 0.78.
        var punch = new ActionId(1);
        var engine = CreateEngine(punch, 0f);
        engine.GetState(Perceiver).Appraisal.SetPraise(punch, -0.6f);
        engine.GetState(Agent).AddRole("father");
        engine.GetState(Agent).AddRole("boxer");
        engine.RoleExpectations.SetExpectedness("boxer", punch, 1f);
        engine.RoleExpectations.SetExpectedness("father", punch, -0.9f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Agent, punch, Patient), 0f,
            new EventAppraisalOverride(activeAgentRole: "father"), out _, out var trace);

        Assert.Equal("father", trace.SelectedRole);
        Assert.Equal(RoleExpectationOrigin.Explicit, trace.Origin);
        Assert.Equal(-0.9f, trace.Expectedness, precision: 5);
        Assert.Equal(0.78f, engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    [Fact]
    public void Scenario6_PoliceRoutineDuty_DampingCalmAdmiration()
    {
        // Полицейский рутинно выполнил долг (гл. 7 с. 161): e = +0.8 →
        // p_mod = 0.6·(1 − 0.4) = 0.36 → спокойное Admiration = 0.36.
        var duty = new ActionId(1);
        var engine = CreateEngine(duty, 0.7f);
        engine.GetState(Perceiver).Appraisal.SetPraise(duty, 0.6f);
        engine.GetState(Agent).AddRole("police");
        engine.RoleExpectations.SetExpectedness("police", duty, 0.8f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Agent, duty, Patient), 0f,
            EventAppraisalOverride.None, out _, out var trace);

        Assert.Equal(0.36f, trace.ModulatedAttribution, precision: 5);
        Assert.Equal(0.36f, engine.GetState(Perceiver).Emotions[EmotionKind.Admiration], precision: 5);
    }

    [Fact]
    public void Scenario7_LifeguardOwnFailure_BoostsSelfReproach()
    {
        // Спасатель не спас — собственный SelfReproach (гл. 3 с. 57, гл. 7 с. 157):
        // agent == perceiver, A2 идёт по собственным ролям, e = −0.9 →
        // p_mod = NoisyOr(0.6, 0.45) = 0.78 → SelfReproach = 0.78.
        var fail = new ActionId(1);
        var engine = CreateEngine(fail, 0f);
        engine.GetState(Perceiver).Appraisal.SetPraise(fail, -0.6f);
        engine.GetState(Perceiver).AddRole("lifeguard");
        engine.RoleExpectations.SetExpectedness("lifeguard", fail, -0.9f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Perceiver, fail, Patient), 0f,
            EventAppraisalOverride.None, out _, out var trace);

        Assert.Equal("lifeguard", trace.SelectedRole);
        Assert.Equal(RoleExpectationOrigin.A2, trace.Origin);
        Assert.Equal(0.78f, engine.GetState(Perceiver).Emotions[EmotionKind.SelfReproach], precision: 5);
    }

    [Fact]
    public void Scenario8_S1Plus2_CompoundUnitAndRoleBoost()
    {
        // Соратник-полицейский украл (стыковка S1 + S2): общая группа u = 0.8 (solidarity к
        // группе), e = −0.8 → p_mod = 0.76: Reproach = 0.76 и дополнительный SelfReproach =
        // p_mod·u·DisassociationFactor = 0.76·0.8·0.6 = 0.3648.
        const int Group = 5;
        var steal = new ActionId(1);
        var engine = CreateEngine(steal, 0f);
        engine.Graph.AddNode(new Node(Group));
        engine.Graph.AddDirectEdge(
            new Edge(engine.Graph.GetNode(Perceiver)!, engine.Graph.GetNode(Group)!, MemberRelationship.Instance));
        engine.SetInitialRelation(Perceiver, Group, new SocialRelation(0f, 0f, 0f, 0.8f));
        Assert.True(engine.KnowMembership(Perceiver, Agent, Group, isMember: true, 1f, Perceiver, 0f));
        engine.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);
        engine.GetState(Agent).AddRole("police");
        engine.RoleExpectations.SetExpectedness("police", steal, -0.8f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Agent, steal, Patient), 0f,
            EventAppraisalOverride.None, out _, out _);

        var emotions = engine.GetState(Perceiver).Emotions;
        Assert.Equal(0.76f, emotions[EmotionKind.Reproach], precision: 5);
        Assert.Equal(0.3648f, emotions[EmotionKind.SelfReproach], precision: 5);
    }

    [Fact]
    public void Scenario9_RumorAboutPoliceThief_CertaintyScaledOnce()
    {
        // Слух о полицейском-воре: Certainty = 0.6, A2 работает через слуховой путь
        // (PerceiveRumor → PerceiveCore c EventAppraisalOverride.None), e = −0.8 →
        // p_mod = 0.76, Reproach = 0.76·0.6 = 0.456 — certainty применена один раз.
        var steal = new ActionId(1);
        var engine = CreateEngine(steal, -0.9f);
        engine.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);
        engine.GetState(Agent).AddRole("police");
        engine.RoleExpectations.SetExpectedness("police", steal, -0.8f);

        var rumor = new KnowledgeItem(
            fromId: Agent, toId: Patient,
            relationship: new ActionKnowledge(agentId: Agent, actionId: steal.Value, patientId: Patient),
            certainty: 0.6f, sourceId: Agent, time: 0f);
        Assert.True(engine.PerceiveRumor(Perceiver, rumor, 1f));

        Assert.Equal(0.456f, engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    [Fact]
    public void Scenario10_UnknownInUniform_ExplicitRoleWorksCauseNull()
    {
        // Неизвестный в форме: UnknownAgent + ActiveAgentRole = «police» (гл. 4 с. 94):
        // e = −0.8 → Reproach = 0.76; причина null — виновник не опознан.
        var steal = new ActionId(1);
        var engine = CreateEngine(steal, 0f);
        engine.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);
        engine.RoleExpectations.SetExpectedness("police", steal, -0.8f);

        engine.Perceive(
            Perceiver, new GameEvent(GameEvent.UnknownAgent, steal, Patient, EventStatus.Occurred, 1f), 0f,
            new EventAppraisalOverride(activeAgentRole: "police"), out _, out var trace);

        Assert.Equal("police", trace.SelectedRole);
        Assert.Equal(RoleExpectationOrigin.Explicit, trace.Origin);
        Assert.Equal(0.76f, trace.ModulatedAttribution, precision: 5);
        Assert.Equal(0.76f, engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
        Assert.Null(engine.GetState(Perceiver).CauseOf(EmotionKind.Reproach));
    }

    // ===================== Нулевая атрибуция и границы =====================

    [Fact]
    public void ZeroAttribution_PraiseZero_NoModulationApplied()
    {
        // praise == 0 при e = −1: атрибуции нет — потенциалы нулевые, IsApplied = false.
        // Ожидание роли вычислено (A2 по ролям агента, спецификация §2.3 допускает вызов
        // источника до активной ветви), но модуляция не применялась.
        var transgress = new ActionId(1);
        var engine = CreateEngine(transgress, 0f);
        engine.GetState(Agent).AddRole("priest");
        engine.RoleExpectations.SetExpectedness("priest", transgress, -1f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Agent, transgress, Patient), 0f,
            EventAppraisalOverride.None, out var potential, out var trace);

        Assert.False(trace.IsApplied);
        Assert.Equal("priest", trace.SelectedRole);
        Assert.Equal(-1f, trace.Expectedness, precision: 5);
        Assert.Equal(0f, potential[EmotionKind.Reproach]);
        Assert.Equal(0f, potential[EmotionKind.SelfReproach]);
        Assert.Equal(0f, engine.GetState(Perceiver).Emotions[EmotionKind.Reproach]);
    }

    [Fact]
    public void NoAgent_ExplicitRoleIgnored_SourceNotCalled()
    {
        // NoAgent атрибуции не имеет: выбор роли пропускается целиком, явная роль
        // игнорируется, источник ожиданий не вызывается ни разу.
        var evt = new ActionId(1);
        var engine = CreateEngine(evt, 0f);
        var source = new FuncRoleSource((_, _, _) => -0.8f);
        engine.CustomRoleExpectationSource = source;
        engine.GetState(Perceiver).Appraisal.SetPraise(evt, -0.6f);

        engine.Perceive(
            Perceiver, new GameEvent(GameEvent.NoAgent, evt, Patient, EventStatus.Occurred, 1f), 0f,
            new EventAppraisalOverride(activeAgentRole: "police"), out var potential, out var trace);

        Assert.Empty(source.Calls);
        Assert.False(trace.IsApplied);
        Assert.Null(trace.SelectedRole);
        Assert.Equal(RoleExpectationOrigin.None, trace.Origin);
        Assert.Equal(0f, trace.Expectedness);
        Assert.Equal(0f, potential[EmotionKind.Reproach]);
    }

    [Fact]
    public void ZeroAttribution_Disconfirmed_ModulationNotApplied()
    {
        // e != 0 и praise != 0, но Disconfirmed: ожидание вычислено, ветвь атрибуции
        // не активна — IsApplied = false, атрибуции нет (ADR-013: свершившееся действие
        // не было совершено — хвалить/порицать нечего).
        var steal = new ActionId(1);
        var engine = CreateEngine(steal, 0f);
        engine.GetState(Agent).AddRole("police");
        engine.RoleExpectations.SetExpectedness("police", steal, -0.8f);
        engine.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);

        engine.Perceive(
            Perceiver, GameEvent.Disconfirmed(Agent, steal, Patient), 0f,
            EventAppraisalOverride.None, out var potential, out var trace);

        Assert.False(trace.IsApplied);
        Assert.Equal("police", trace.SelectedRole);
        Assert.Equal(-0.8f, trace.Expectedness, precision: 5);
        Assert.Equal(0f, potential[EmotionKind.Reproach]);
        Assert.Equal(0f, engine.GetState(Perceiver).Emotions[EmotionKind.Reproach]);
    }

    // ===================== A2: перебор ролей и детерминизм =====================

    [Fact]
    public void A2_MultipleRoles_MaxAbsWinsOverPositive()
    {
        // {boxer: +0.8, father: −0.9} → −0.9: больший модуль побеждает.
        var act = new ActionId(1);
        var engine = CreateEngine(act, 0f);
        engine.GetState(Agent).AddRole("boxer");
        engine.GetState(Agent).AddRole("father");
        engine.RoleExpectations.SetExpectedness("boxer", act, 0.8f);
        engine.RoleExpectations.SetExpectedness("father", act, -0.9f);
        engine.GetState(Perceiver).Appraisal.SetPraise(act, -0.6f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Agent, act, Patient), 0f,
            EventAppraisalOverride.None, out _, out var trace);

        Assert.Equal("father", trace.SelectedRole);
        Assert.Equal(-0.9f, trace.Expectedness, precision: 5);
        Assert.Equal(0.78f, engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    [Fact]
    public void A2_EqualModules_NegativeWins_RegardlessOfInsertionOrder()
    {
        // Равные модули +0.8/−0.8 → −0.8 независимо от порядка добавления ролей.
        var act = new ActionId(1);
        var first = CreateEngine(act, 0f);
        first.GetState(Agent).AddRole("boxer");
        first.GetState(Agent).AddRole("father");
        var second = CreateEngine(act, 0f);
        second.GetState(Agent).AddRole("father");
        second.GetState(Agent).AddRole("boxer");

        foreach (var engine in new[] { first, second })
        {
            engine.RoleExpectations.SetExpectedness("boxer", act, 0.8f);
            engine.RoleExpectations.SetExpectedness("father", act, -0.8f);
            engine.GetState(Perceiver).Appraisal.SetPraise(act, -0.6f);
            engine.Perceive(
                Perceiver, GameEvent.Occurred(Agent, act, Patient), 0f,
                EventAppraisalOverride.None, out _, out var trace);

            Assert.Equal("father", trace.SelectedRole);
            Assert.Equal(-0.8f, trace.Expectedness, precision: 5);
            Assert.Equal(0.76f, engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
        }
    }

    [Fact]
    public void A2_EqualValueAndSign_LexicographicallySmallerRoleWins()
    {
        // Две роли с равным значением и знаком (−0.8): SelectedRole — лексикографически
        // меньшая роль (OrdinalIgnoreCase): «a-boxer» < «b-father».
        var act = new ActionId(1);
        var engine = CreateEngine(act, 0f);
        engine.GetState(Agent).AddRole("b-father");
        engine.GetState(Agent).AddRole("a-boxer");
        engine.RoleExpectations.SetExpectedness("b-father", act, -0.8f);
        engine.RoleExpectations.SetExpectedness("a-boxer", act, -0.8f);
        engine.GetState(Perceiver).Appraisal.SetPraise(act, -0.6f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Agent, act, Patient), 0f,
            EventAppraisalOverride.None, out _, out var trace);

        Assert.Equal("a-boxer", trace.SelectedRole);
        Assert.Equal(-0.8f, trace.Expectedness, precision: 5);
    }

    [Fact]
    public void A2_UnknownAgentWithoutExplicitRole_NoExpectation()
    {
        // UnknownAgent без явной роли: A2 невозможен (агент не опознан) → e = 0,
        // Origin = None; атрибуция при ненулевом praise работает как в S1 (побитово).
        var steal = new ActionId(1);
        var engine = CreateEngine(steal, 0f);
        engine.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);
        engine.RoleExpectations.SetExpectedness("police", steal, -0.8f);

        engine.Perceive(
            Perceiver, new GameEvent(GameEvent.UnknownAgent, steal, Patient, EventStatus.Occurred, 1f), 0f,
            EventAppraisalOverride.None, out var potential, out var trace);

        Assert.Equal(RoleExpectationOrigin.None, trace.Origin);
        Assert.Null(trace.SelectedRole);
        Assert.Equal(0f, trace.Expectedness);
        // e = 0 → p_mod = p побитово: S1-значение |praise|·Certainty.
        Assert.Equal(0.6f, potential[EmotionKind.Reproach], precision: 5);
        Assert.True(trace.IsApplied);
    }

    [Fact]
    public void ExplicitRole_MistakenAttribution_UsesGivenRoleNotAgentRoles()
    {
        // Ошибочная атрибуция: у агента роль «doctor», но наблюдатель видит «police» —
        // оценивается только явная роль, A2 не выполняется (источник вызван один раз).
        var steal = new ActionId(1);
        var engine = CreateEngine(steal, 0f);
        engine.GetState(Agent).AddRole("doctor");
        var source = new FuncRoleSource((_, role, _) => role == "police" ? -0.8f : 0.3f);
        engine.CustomRoleExpectationSource = source;
        engine.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Agent, steal, Patient), 0f,
            new EventAppraisalOverride(activeAgentRole: "police"), out _, out var trace);

        Assert.Equal("police", trace.SelectedRole);
        Assert.Equal(RoleExpectationOrigin.Explicit, trace.Origin);
        Assert.Single(source.Calls);
        Assert.Equal("police", source.Calls[0].Role);
        Assert.Equal(0.76f, engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    // ===================== B2: единая нормализация внешних значений =====================

    [Fact]
    public void ExplicitRole_NonFiniteSourceValue_Rejected()
    {
        // NaN/±∞ из внешнего источника — на ЯВНОЙ роли — отклоняются немедленно.
        foreach (var bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            var steal = new ActionId(1);
            var engine = CreateEngine(steal, 0f);
            engine.CustomRoleExpectationSource = new FuncRoleSource((_, _, _) => bad);
            engine.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                engine.Perceive(
                    Perceiver, GameEvent.Occurred(Agent, steal, Patient), 0f,
                    new EventAppraisalOverride(activeAgentRole: "police")));
        }
    }

    [Fact]
    public void ExplicitRole_OutOfRangeSourceValue_Clamped()
    {
        // Конечное значение вне [-1,1] клампится: +2 → +1 (демпфирование), −2 → −1 (усиление).
        var steal = new ActionId(1);
        var engineHigh = CreateEngine(steal, 0f);
        engineHigh.CustomRoleExpectationSource = new FuncRoleSource((_, _, _) => 2f);
        engineHigh.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);
        engineHigh.Perceive(
            Perceiver, GameEvent.Occurred(Agent, steal, Patient), 0f,
            new EventAppraisalOverride(activeAgentRole: "police"), out _, out var traceHigh);
        Assert.Equal(1f, traceHigh.Expectedness, precision: 5);
        Assert.Equal(0.3f, engineHigh.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);

        var engineLow = CreateEngine(steal, 0f);
        engineLow.CustomRoleExpectationSource = new FuncRoleSource((_, _, _) => -2f);
        engineLow.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);
        engineLow.Perceive(
            Perceiver, GameEvent.Occurred(Agent, steal, Patient), 0f,
            new EventAppraisalOverride(activeAgentRole: "police"), out _, out var traceLow);
        Assert.Equal(-1f, traceLow.Expectedness, precision: 5);
        Assert.Equal(0.8f, engineLow.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    [Fact]
    public void A2_SingleRole_NonFiniteSourceValue_Rejected()
    {
        // NaN из внешнего источника — на ЕДИНСТВЕННОЙ роли A2 — отклоняется.
        var steal = new ActionId(1);
        var engine = CreateEngine(steal, 0f);
        engine.GetState(Agent).AddRole("police");
        engine.CustomRoleExpectationSource = new FuncRoleSource((_, _, _) => float.NaN);
        engine.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            engine.Perceive(
                Perceiver, GameEvent.Occurred(Agent, steal, Patient), 0f, EventAppraisalOverride.None));
    }

    [Fact]
    public void A2_MultipleRoles_NonFirstInvalidValue_NotSkipped()
    {
        // Невалидное значение на НЕ-ПЕРВОЙ роли A2 не может быть пропущено: каждая роль
        // источника нормализуется до сравнений (B2). Счётный источник: первый ответ валиден
        // (0.3), второй — NaN → исключение независимо от порядка итерации множества ролей.
        var steal = new ActionId(1);
        var engine = CreateEngine(steal, 0f);
        engine.GetState(Agent).AddRole("boxer");
        engine.GetState(Agent).AddRole("father");
        int calls = 0;
        engine.CustomRoleExpectationSource = new FuncRoleSource((_, _, _) => calls++ == 0 ? 0.3f : float.NaN);
        engine.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            engine.Perceive(
                Perceiver, GameEvent.Occurred(Agent, steal, Patient), 0f, EventAppraisalOverride.None));
    }

    [Fact]
    public void A2_MultipleRoles_NotFirstOutOfRangeValue_ClampedAndWins()
    {
        // Конечное вне диапазона на не-первой роли клампится и участвует в выборе:
        // +1.5 → +1 (|1| > |0.3|) → победа конгруэнтной роли, p_mod = 0.6·(1 − 0.5) = 0.3.
        var steal = new ActionId(1);
        var engine = CreateEngine(steal, 0f);
        engine.GetState(Agent).AddRole("boxer");
        engine.GetState(Agent).AddRole("father");
        int calls = 0;
        var source = new FuncRoleSource((_, _, _) => calls++ == 0 ? 0.3f : 1.5f);
        engine.CustomRoleExpectationSource = source;
        engine.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Agent, steal, Patient), 0f,
            EventAppraisalOverride.None, out _, out var trace);

        Assert.Equal(2, source.Calls.Count);
        Assert.Equal(1f, trace.Expectedness, precision: 5);
        Assert.Equal(0.3f, engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    // ===================== Граница субъективности: per-perceiver источник =====================

    [Fact]
    public void PerPerceiverSource_TwoObserversDifferentExpectation()
    {
        // Два наблюдателя получают разное e для одной роли «police» — фактическая передача
        // perceiverId в IRoleExpectationSource (граница субъективности C2).
        var steal = new ActionId(1);
        var engine = CreateEngine(steal, 0f);
        var source = new FuncRoleSource((perceiverId, role, _) =>
            perceiverId == Perceiver ? -0.8f : 0.8f);
        engine.CustomRoleExpectationSource = source;
        engine.GetState(Agent).AddRole("police");
        engine.GetState(Perceiver).Appraisal.SetPraise(steal, -0.6f);
        engine.GetState(Patient).Appraisal.SetPraise(steal, -0.6f);

        var evt = GameEvent.Occurred(Agent, steal, Perceiver);
        engine.Perceive(Perceiver, evt, 0f, EventAppraisalOverride.None);
        engine.Perceive(Patient, evt, 0f, EventAppraisalOverride.None);

        Assert.Equal(0.76f, engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
        Assert.Equal(0.36f, engine.GetState(Patient).Emotions[EmotionKind.Reproach], precision: 5);
        Assert.Equal(2, source.Calls.Count);
        Assert.Contains((Perceiver, "police"), source.Calls);
        Assert.Contains((Patient, "police"), source.Calls);
    }

    // ===================== Роли NpcState: нормализация и идемпотентность =====================

    [Fact]
    public void NpcStateRoles_NormalizationAndIdempotency()
    {
        var state = new NpcState(1);

        // Хранение после Trim; « Police », «police» и «POLICE» — одна роль.
        state.AddRole(" Police ");
        state.AddRole("police");
        Assert.Single(state.ToRolesSnapshot());
        Assert.True(state.HasRole("POLICE"));
        Assert.True(state.HasRole("  police  "));

        // Детерминированный снимок: сортировка OrdinalIgnoreCase.
        state.AddRole("alpha");
        Assert.Equal(new[] { "alpha", "Police" }, state.ToRolesSnapshot());

        // Ошибки не скрываются: null/пустая/пробельная строка — ArgumentException.
        Assert.Throws<ArgumentNullException>(() => state.AddRole(null!));
        Assert.Throws<ArgumentException>(() => state.AddRole(""));
        Assert.Throws<ArgumentException>(() => state.AddRole("   "));
        Assert.Throws<ArgumentNullException>(() => state.HasRole(null!));
        Assert.Throws<ArgumentException>(() => state.RemoveRole("  "));

        // Удаление регистронезависимо; повторное — false.
        Assert.True(state.RemoveRole("  POLICE  "));
        Assert.False(state.RemoveRole("police"));
        Assert.Equal(new[] { "alpha" }, state.ToRolesSnapshot());
    }

    // ===================== Pride: собственное похвальное действие =====================

    [Fact]
    public void OwnPraiseworthyAction_IncongruityBoostsPride()
    {
        // Характеристика 7.1 (Pride): p_mod применяется и к собственному похвальному
        // действию — автор опубликовал «не свой» роман: e = −0.8 → Pride = 0.76.
        var publish = new ActionId(1);
        var engine = CreateEngine(publish, 0f);
        engine.GetState(Perceiver).AddRole("author");
        engine.RoleExpectations.SetExpectedness("author", publish, -0.8f);
        engine.GetState(Perceiver).Appraisal.SetPraise(publish, 0.6f);

        engine.Perceive(
            Perceiver, GameEvent.Occurred(Perceiver, publish, Patient), 0f,
            EventAppraisalOverride.None, out _, out var trace);

        Assert.True(trace.IsApplied);
        Assert.Equal(0.76f, engine.GetState(Perceiver).Emotions[EmotionKind.Pride], precision: 5);
    }
}
