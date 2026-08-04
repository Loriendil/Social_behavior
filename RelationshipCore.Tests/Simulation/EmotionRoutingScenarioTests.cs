using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;
using RelationshipCore.Tests.Dynamics;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Раунд правок 2, задача 1: эталонный сценарий из ручного теста 2026-07-07 (TASK_fixes_round2.md),
/// воспроизведённый как интеграционный тест. Три персонажа, четыре события, dc=1, t=0 везде.
/// Проверяет, что маршрутизация социального эффекта эмоции адресуется исключительно causeId =
/// evt.AgentId, и что самопричинённые эмоции (causeId == perceiverId) НЕ создают/не меняют ребро
/// отношения вовсе (раньше fallback ошибочно откатывал эффект на пациента — "обвинение жертвы").
///
/// После E1-A1 attitude к NPC выводится из Liking социального ребра, поэтому пациенты событий
/// здесь — не-NPC сущности (100, 101): attitude берётся из Appraisal, а социальный эффект всё
/// равно адресуется только агенту. Это изолирует проверку маршрутизации от петли обратной связи
/// attitude-из-liking.
/// </summary>
public class EmotionRoutingScenarioTests
{
    private const int SelfHarmPatient = 100;
    private const int JoyPatient = 101;

    private static (SocialDynamicsEngine Engine, DeepGraph Graph) BuildScenario()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);

        foreach (var id in new[] { 1, 2, 3, SelfHarmPatient, JoyPatient })
        {
            graph.AddNode(new Node(id));
        }

        engine.RegisterNpc(1, new Personality(0.60f, 0.54f));
        engine.RegisterNpc(2, new Personality(0.10f, -0.23f));
        engine.RegisterNpc(3, new Personality(0.32f, -0.66f));

        engine.GetState(1).Appraisal.SetAttitude(1, 0.90f);
        engine.GetState(1).Appraisal.SetAttitude(SelfHarmPatient, 0.20f);

        engine.GetState(2).Appraisal.SetAttitude(2, 0.22f);

        engine.GetState(3).Appraisal.SetAttitude(3, 0.67f);
        engine.GetState(3).Appraisal.SetAttitude(JoyPatient, 0.80f);
        engine.GetState(3).Appraisal.SetAttitude(SelfHarmPatient, -0.80f);

        // Единственное социальное ребро в стенде: 2->1, чтобы attitude к NPC-пациенту
        // бралось из Liking (E1-A1), а не из Appraisal.
        engine.SetInitialRelation(2, 1, new SocialRelation(liking: -0.10f, dominance: 0f, familiarity: 0f, solidarity: 0f));

        actions.SetEffect(new ActionId(1), 0.50f);
        actions.SetEffect(new ActionId(2), -0.56f);

        engine.GetState(1).Appraisal.SetPraise(new ActionId(1), 1.00f);
        engine.GetState(2).Appraisal.SetPraise(new ActionId(2), 0.50f);
        engine.GetState(3).Appraisal.SetPraise(new ActionId(0), 0.00f);

        // ⟨p=1,a=1,act=2,pat=SelfHarmPatient⟩: самопричинённое вредное действие.
        engine.Perceive(1, new GameEvent(agentId: 1, action: new ActionId(2), patientId: SelfHarmPatient, dc: 1f), time: 0f);
        // ⟨p=2,a=1,act=1,pat=1⟩: NPC2 воспринимает "выгодное для NPC1" действие NPC1 против себя.
        engine.Perceive(2, new GameEvent(agentId: 1, action: new ActionId(1), patientId: 1, dc: 1f), time: 0f);
        // ⟨p=3,a=2,act=1,pat=JoyPatient⟩: NPC3 наблюдает выгодное действие NPC2.
        engine.Perceive(3, new GameEvent(agentId: 2, action: new ActionId(1), patientId: JoyPatient, dc: 1f), time: 0f);
        // ⟨p=3,a=1,act=2,pat=SelfHarmPatient⟩: NPC3 наблюдает вредное действие NPC1;
        // агент=1, пациент=SelfHarmPatient — проверка, что эффект идёт к агенту, а не к пациенту.
        engine.Perceive(3, new GameEvent(agentId: 1, action: new ActionId(2), patientId: SelfHarmPatient, dc: 1f), time: 0f);

        return (engine, graph);
    }

    [Fact]
    public void Scenario_EmotionsMatchTaskExpectations()
    {
        var (engine, _) = BuildScenario();

        FloatAssert.Approximately(0.4826f, engine.GetState(1).Emotions[EmotionKind.Distress], 0.01f);
        FloatAssert.Approximately(0.2655f, engine.GetState(2).Emotions[EmotionKind.Distress], 0.01f);
        // Joy от двух событий: merge берёт максимум (0.7540 от второго, 0.7888 от четвёртого).
        FloatAssert.Approximately(0.7888f, engine.GetState(3).Emotions[EmotionKind.Joy], 0.01f);

        // Задача 2: praise₃(action 1) не задан у владельца 3 (есть только action 0) — Admiration не должна возникать.
        Assert.Equal(0f, engine.GetState(3).Emotions[EmotionKind.Admiration]);
    }

    [Fact]
    public void Scenario_SelfCausedHarm_NeverCreatesRelationEdge()
    {
        // Главная проверка задачи 1: перceiver=1=agent причинил вред и испытал distress —
        // раньше fallback ошибочно понижал liking/dominance к пациенту ("обвинение жертвы"). Теперь
        // самопричинённая эмоция социального эффекта не даёт вовсе — ребро к пациенту не создаётся.
        var (_, graph) = BuildScenario();

        var edge = graph.GetEdge<RelationshipCore.Dynamics.SocialRelation>(graph.GetNode(1)!, graph.GetNode(SelfHarmPatient)!);
        Assert.Null(edge);
    }

    [Fact]
    public void Scenario_RelationTowardCause_NotPatient()
    {
        var (_, graph) = BuildScenario();

        // 2->1: distress вызван причиной-агентом 1.
        var rel21 = (RelationshipCore.Dynamics.SocialRelation)graph.GetEdge<RelationshipCore.Dynamics.SocialRelation>(graph.GetNode(2)!, graph.GetNode(1)!)!.Relationship;
        Assert.True(rel21.Liking < 0f);
        Assert.True(rel21.Dominance < 0f);
        Assert.Equal(0f, rel21.Solidarity); // клампится снизу на 0 (Solidarity ∈ [0,1])

        // 3->2: joy вызвана причиной-агентом 2 (не пациентом JoyPatient).
        var rel32 = (RelationshipCore.Dynamics.SocialRelation)graph.GetEdge<RelationshipCore.Dynamics.SocialRelation>(graph.GetNode(3)!, graph.GetNode(2)!)!.Relationship;
        Assert.True(rel32.Liking > 0f);
        Assert.Equal(0f, rel32.Dominance); // admiration исчезает после задачи 2 — dominance не сдвигается

        // 3->1: joy вызвана причиной-агентом 1 (четвёртое событие). Это прямая проверка,
        // что эффект идёт к агенту, а не к пациенту SelfHarmPatient.
        var rel31 = (RelationshipCore.Dynamics.SocialRelation)graph.GetEdge<RelationshipCore.Dynamics.SocialRelation>(graph.GetNode(3)!, graph.GetNode(1)!)!.Relationship;
        Assert.True(rel31.Liking > 0f);
        Assert.Equal(0f, rel31.Dominance);
        Assert.Equal(0f, rel31.Solidarity);

        // Рёбра к пациентам (не-NPC сущностям) не должны появиться — социальный эффект адресуется агенту.
        Assert.Null(graph.GetEdge<RelationshipCore.Dynamics.SocialRelation>(graph.GetNode(3)!, graph.GetNode(SelfHarmPatient)!));
        Assert.Null(graph.GetEdge<RelationshipCore.Dynamics.SocialRelation>(graph.GetNode(3)!, graph.GetNode(JoyPatient)!));
    }

    [Fact]
    public void Scenario_FamiliarityStaysFrozenEverywhere()
    {
        var (_, graph) = BuildScenario();

        foreach (var from in new[] { 1, 2, 3 })
        {
            foreach (var to in new[] { 1, 2, 3 })
            {
                if (from == to) continue;
                // Безусловная проверка: familiarity остаётся 0 на каждом существующем ребре.
                // Раньше условный if (edge is ...) пропускал assert при отсутствии ребра —
                // тест зеленел даже на пустом графе.
                var edge = graph.GetEdge<RelationshipCore.Dynamics.SocialRelation>(graph.GetNode(from)!, graph.GetNode(to)!);
                var rel = (edge?.Relationship as RelationshipCore.Dynamics.SocialRelation) ?? RelationshipCore.Dynamics.SocialRelation.Neutral;
                Assert.Equal(0f, rel.Familiarity);
            }
        }
    }
}
