using System.IO;
using RelationshipCore;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Groups;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;
using RelationshipSimulator;

namespace RelationshipSimulator.Tests;

/// <summary>
/// Слой сессии подэтапа S1 (TASK_GLM_oconnor_synergy_s1.md §5.7.5): различие трёх состояний
/// членства переживает Save/Load и replay из снапшота baseline; reset откатывает знание
/// (установившаяся семантика «конфиг таблиц»); KnowMembership работает поверх сессии.
/// </summary>
public class OConnorSynergySessionTests
{
    private static void Configure(SimulationSession session)
    {
        // Группа 99 — не-NPC узел (объект), как в этапе B: KnowMembership требует её
        // существования в графе.
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objects: new[] { 99 });
    }

    private static IRelationship? BeliefOf(SimulationSession session, int knower, int subject, int group)
    {
        var owner = session.Graph.GetNode(knower);
        var subjectNode = session.Graph.GetNode(subject);
        var groupNode = session.Graph.GetNode(group);
        if (owner is null || subjectNode is null || groupNode is null)
        {
            return null;
        }

        return session.Graph.GetNodeEdge(owner, subjectNode, groupNode, typeof(MembershipBelief))
            ?.Relationship;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveLoad_PreservesBothBeliefStates(bool isMember)
    {
        var session = new SimulationSession();
        Configure(session);
        Assert.True(session.Engine.KnowMembership(1, 2, 99, isMember, 1f, 1, 0f));

        string path = Path.Combine(Path.GetTempPath(), $"s1-{Guid.NewGuid():N}.json");
        try
        {
            await session.SaveToAsync(path, Array.Empty<EventRow>());

            var loaded = new SimulationSession();
            var result = await loaded.LoadFromAsync(path);
            Assert.True(result.Success);

            var belief = Assert.IsType<MembershipBelief>(BeliefOf(loaded, 1, 2, 99));
            Assert.Equal(isMember, belief.IsMember);
            var item = Assert.Single(loaded.Engine.RumorsOf(1));
            Assert.Equal(isMember, ((MembershipBelief)item.Relationship).IsMember);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task SaveLoad_UnknownState_StaysUnknown()
    {
        var session = new SimulationSession();
        Configure(session);

        string path = Path.Combine(Path.GetTempPath(), $"s1-{Guid.NewGuid():N}.json");
        try
        {
            await session.SaveToAsync(path, Array.Empty<EventRow>());
            var loaded = new SimulationSession();
            Assert.True((await loaded.LoadFromAsync(path)).Success);

            Assert.Null(BeliefOf(loaded, 1, 2, 99));
            Assert.Empty(loaded.Engine.RumorsOf(1));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Reset_RebuildsFromConfig_KnowledgeDropped()
    {
        // Установившаяся семантика reset (конфиг таблиц): субъективное знание — не таблица,
        // reset возвращает Unknown; различие состояний НЕ схлопывается миграцией —
        // оно живёт в графе/слухах, которые reset пересоздаёт из конфига.
        var session = new SimulationSession();
        Configure(session);
        Assert.True(session.Engine.KnowMembership(1, 2, 99, true, 1f, 1, 0f));

        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());

        Assert.Null(BeliefOf(session, 1, 2, 99));
        Assert.Empty(session.Engine.RumorsOf(1));
    }

    [Fact]
    public async Task ReplayFromSnapshot_KeepsBeliefAndProducesPride()
    {
        // Replay из снапшота baseline: загруженное убеждение живёт и в baseline-движке
        // SampleEmotions — Pride переживается и в прогоне, и на replay-сетке.
        var session = new SimulationSession();
        Configure(session);
        // Объективное членство перцепиента в группе + субъективное убеждение об агенте;
        // solidarity к агенту задаёт u = 0.9.
        var perceiverNode = session.Graph.GetNode(1)!;
        var groupNode = session.Graph.GetNode(99)!;
        session.Graph.AddDirectEdge(new RelationshipCore.Edges.Edge(perceiverNode, groupNode, MemberRelationship.Instance));
        session.Engine.SetInitialRelation(1, 2, new RelationshipCore.Dynamics.SocialRelation(0f, 0f, 0f, 0.9f));
        Assert.True(session.Engine.KnowMembership(1, 2, 99, true, 1f, 1, 0f));
        session.AddAction();
        session.Actions.SetEffect(new ActionId(1), 0.5f);
        session.Engine.GetState(1).Appraisal.SetPraise(new ActionId(1), 0.8f);

        var events = new[]
        {
            new EventRow { Kind = StepKind.Event, PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 1f },
        };

        string path = Path.Combine(Path.GetTempPath(), $"s1-replay-{Guid.NewGuid():N}.json");
        try
        {
            // Снимок ДО прогона: убеждение и объективное членство входят в снапшот.
            await session.SaveToAsync(path, Array.Empty<EventRow>());
            var loaded = new SimulationSession();
            Assert.True((await loaded.LoadFromAsync(path)).Success);

            // Новый шаг поверх загрузки: Pride = 0.8·0.9 = 0.72 и в живом прогоне...
            var run = loaded.RunScenario(events, reset: false);
            Assert.True(run.Success);
            Assert.Equal(0.72f, loaded.Engine.GetState(1).Emotions[EmotionKind.Pride], precision: 5);

            // ...и на replay-сетке (baseline-движок восстановлен из загруженного снапшота).
            var grid = loaded.SampleEmotions(2);
            var atOne = grid.Single(s => s.NpcId == 1 && s.Time == 1f);
            Assert.Equal(0.72f, atOne.Emotions[EmotionKind.Pride], precision: 5);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
