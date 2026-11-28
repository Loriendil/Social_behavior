using System.IO;
using RelationshipCore.Dynamics;
using RelationshipCore.Persistence;
using RelationshipSimulator;

namespace RelationshipSimulator.Tests;

/// <summary>
/// Слой сессии этапа B (TASK_stageB_core_attraction_rev1.md, §4): реестр объектов
/// (AddObject/RemoveObject/Objects с каскадом знаний), шаг ObjectPerception в прогоне
/// и реплее, валидация строк, пересоздание объектов конфигом при reset.
/// </summary>
public class ObjectSessionTests
{
    [Fact]
    public void AddObject_CreatesGraphNodeWithoutNpcState()
    {
        var session = new SimulationSession();
        session.AddNpc(); // id 1

        int objectId = session.AddObject();

        // Единое пространство идентификаторов с NPC (E6-W3: счётчик по всем узлам).
        Assert.Equal(2, objectId);
        Assert.NotNull(session.Graph.GetNode(objectId));
        Assert.False(session.Engine.TryGetState(objectId, out _));
        Assert.Equal(new[] { 2 }, session.Objects);
    }

    [Fact]
    public void RemoveObject_CascadesEdgesAndKnowledge_SurvivorsUntouched()
    {
        var session = new SimulationSession();
        int npc1 = session.AddNpc(); // 1
        int npc2 = session.AddNpc(); // 2
        int objectId = session.AddObject(); // 3
        session.AddAction();
        session.Actions.SetEffect(new ActionId(1), -0.8f);
        session.Engine.SetInitialRelation(1, 2, new SocialRelation(0.4f, 0f, 0f, 0f));

        // Очевидец 2 знает о действии (1 → объект): запись хранилища и косвенное ребро знания.
        session.Engine.Perceive(npc2, GameEvent.Occurred(npc1, new ActionId(1), objectId), 0f);
        Assert.Single(session.Engine.RumorsOf(npc2));
        Assert.Single(session.Graph.GetIndirectEdges(session.Graph.GetNode(npc2)!));

        Assert.True(session.RemoveObject(objectId));

        Assert.Null(session.Graph.GetNode(objectId));
        Assert.Empty(session.Engine.RumorsOf(npc2)); // знание о паре с объектом вычищено
        Assert.Empty(session.Graph.GetIndirectEdges(session.Graph.GetNode(npc2)!));
        Assert.Empty(session.Objects);
        // Незатронутое отношением знание: ребро 1→2 и оба NPC целы.
        Assert.NotNull(session.Graph.GetNode(npc1));
        Assert.NotNull(session.Graph.GetNode(npc2));
        Assert.Equal(0.4f, session.Engine.GetCurrentRelation(1, 2)!.Liking, precision: 4);
    }

    [Fact]
    public void RemoveObject_UnknownId_ReturnsFalse()
    {
        var session = new SimulationSession();
        session.AddNpc();

        Assert.False(session.RemoveObject(999));
    }

    [Fact]
    public void RemoveObject_NpcId_Throws()
    {
        var session = new SimulationSession();
        int npcId = session.AddNpc();

        Assert.Throws<InvalidOperationException>(() => session.RemoveObject(npcId));
    }

    [Fact]
    public void RunScenario_ObjectPerceptionStep_RoutedToEngine()
    {
        var session = new SimulationSession();
        session.AddNpc(); // 1
        int objectId = session.AddObject(); // 2
        session.Engine.GetState(1).Appraisal.SetAttitude(objectId, 0.80f);

        var result = session.RunScenario(new[]
        {
            new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = objectId, Time = 0f },
        }, reset: false);

        Assert.True(result.Success);
        Assert.Equal(0.80f, session.Engine.GetState(1).Emotions[EmotionKind.Appreciation], precision: 4);
    }

    [Fact]
    public void RunScenario_ObjectPerceptionAndEventInOneMoment_TwoPhases()
    {
        // B-1, момент t=30 на уровне сессии: событие и встреча в одном t — Joy = 0.75 и
        // Enmity = 0.60 одновременно (ADR-015): встреча читает Liking до применения дельты шага.
        var session = new SimulationSession();
        session.AddNpc(); // 1
        session.AddNpc(); // 2
        session.AddAction();
        session.Actions.SetEffect(new ActionId(1), 0.6f);
        session.Engine.GetState(1).Appraisal.SetAttitude(1, 0.90f);
        session.Engine.SetInitialRelation(1, 2, new SocialRelation(-0.60f, 0f, 0f, 0f));

        var result = session.RunScenario(new[]
        {
            new EventRow { Kind = StepKind.Event, PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
            new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 2, Time = 0f },
        }, reset: false);

        Assert.True(result.Success);
        var state = session.Engine.GetState(1);
        Assert.Equal(0.75f, state.Emotions[EmotionKind.Joy], precision: 4);
        Assert.Equal(0.60f, state.Emotions[EmotionKind.Enmity], precision: 4);
    }

    [Fact]
    public void RunScenario_ObjectPerception_ValidationRejectsUnknownObjectAndUnregisteredPerceiver()
    {
        var session = new SimulationSession();
        session.AddNpc(); // 1

        var badObject = session.RunScenario(new[]
        {
            new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 999, Time = 0f },
        }, reset: false);

        Assert.False(badObject.Success);
        Assert.Contains("999", badObject.Error);
        Assert.Contains("объект встречи отсутствует", badObject.Error);

        var badPerceiver = session.RunScenario(new[]
        {
            new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 42, PatientId = 1, Time = 0f },
        }, reset: false);

        Assert.False(badPerceiver.Success);
        Assert.Contains("42", badPerceiver.Error);
        Assert.Contains("не зарегистрирован как NPC", badPerceiver.Error);
    }

    [Fact]
    public void ResetPreservingConfig_RecreatesObjects_ResetDoesNotResurrectRemoved()
    {
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            new[] { new AttitudeConfig(1, 100, 0.8f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objects: new[] { 100 });

        Assert.Equal(new[] { 100 }, session.Objects);
        Assert.NotNull(session.Graph.GetNode(100));

        // Reset-прогон пересоздаёт объекты из конфига — replay их не теряет.
        var result = session.RunScenario(Array.Empty<EventRow>(), reset: true);
        Assert.True(result.Success);
        Assert.Equal(new[] { 100 }, session.Objects);
        Assert.Equal(0.8f, session.Engine.GetState(1).Appraisal.GetAttitude(100), precision: 4);

        // Удалённый объект не воскрешается конфигом.
        Assert.True(session.RemoveObject(100));
        var afterRemoval = session.RunScenario(Array.Empty<EventRow>(), reset: true);
        Assert.True(afterRemoval.Success);
        Assert.Empty(session.Objects);
    }

    [Fact]
    public void SampleEmotions_ObjectPerceptionStep_Replayed()
    {
        // Replay графика идёт по тем же правилам, что и прогон (§4.4): шаг встречи
        // воспроизводится на движке baseline — иначе график расходился бы с результатами.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            new[] { new AttitudeConfig(1, 2, 0.8f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objects: new[] { 2 });

        session.RunScenario(new[]
        {
            new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 2, Time = 0f },
        }, reset: true);

        var grid = session.SampleEmotions(2);
        var atObject = grid.Single(s => s.NpcId == 1 && s.Time == 0f);
        Assert.Equal(0.8f, atObject.Emotions[EmotionKind.Appreciation], precision: 4);
    }

    [Fact]
    public async Task SaveLoad_ObjectPerceptionStep_RoundTripsThroughSession()
    {
        var session = new SimulationSession();
        session.AddNpc(); // 1
        int objectId = session.AddObject(); // 2
        string path = Path.Combine(Path.GetTempPath(), $"attraction-{Guid.NewGuid():N}.json");
        try
        {
            await session.SaveToAsync(path, new[]
            {
                new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = objectId, Time = 0f },
            });

            var loaded = new SimulationSession();
            var result = await loaded.LoadFromAsync(path);

            Assert.True(result.Success);
            var step = Assert.Single(result.Events!);
            Assert.Equal(StepKind.ObjectPerception, step.Kind);
            Assert.Equal(objectId, step.PatientId);
            // Узел объекта пережил save/load.
            Assert.Equal(new[] { objectId }, loaded.Objects);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
