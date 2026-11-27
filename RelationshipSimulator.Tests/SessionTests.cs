using System.IO;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;
using RelationshipSimulator;

namespace RelationshipSimulator.Tests;

/// <summary>
/// Unit-тесты SimulationSession без STA-потока и без рефлексии (E7-T3): сессия — обычный класс,
/// тестируется напрямую. Покрывает AddNpc/RemoveNpc, RunScenario/Reset, Save/Load, E6-W3.
/// </summary>
public class SessionTests
{
    [Fact]
    public void BuildResultsSummary_NoEvents_ShowsAllEmotionsAsZero()
    {
        // E5-W1: сводка без прогона показывает нулевые эмоции для всех NPC.
        var session = new SimulationSession();
        session.AddNpc();
        session.AddNpc();

        string summary = session.BuildResultsSummary(session.RegisteredNpcIds);

        foreach (var kind in EmotionVector.AllKinds)
        {
            Assert.Contains($"{kind}=0.00", summary);
        }
    }

    [Fact]
    public void AddNpc_ReturnsIncrementingIds_RegistersInEngineAndGraph()
    {
        var session = new SimulationSession();

        int id1 = session.AddNpc();
        int id2 = session.AddNpc();

        Assert.Equal(1, id1);
        Assert.Equal(2, id2);
        Assert.NotNull(session.Engine.GetState(1));
        Assert.NotNull(session.Engine.GetState(2));
        Assert.NotNull(session.Graph.GetNode(1));
        Assert.NotNull(session.Graph.GetNode(2));
    }

    [Fact]
    public void RemoveNpc_RemovesFromEngineAndGraph()
    {
        var session = new SimulationSession();
        int id = session.AddNpc();

        bool removed = session.RemoveNpc(id);

        Assert.True(removed);
        Assert.Throws<InvalidOperationException>(() => session.Engine.GetState(id));
        Assert.Null(session.Graph.GetNode(id));
    }

    [Fact]
    public void RemoveNpc_ThenResetRun_DoesNotResurrectNpc()
    {
        // R4-D3: удалённый NPC вычищается из _lastConfig и не возвращается при RunScenario(reset: true).
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            new[] { new AttitudeConfig(2, 1, 0.5f) },
            Array.Empty<PraiseConfig>(),
            new[] { new InitialRelationConfig(1, 2, 0.6f, 0f, 0f, 0f) });

        Assert.True(session.RemoveNpc(2));
        var result = session.RunScenario(Array.Empty<EventRow>(), reset: true);

        Assert.True(result.Success);
        Assert.Equal(new[] { 1 }, session.RegisteredNpcIds);
        Assert.Null(session.Graph.GetNode(2));
        // Связанные записи конфига тоже вычищены — отношение 1→2 не воскресло.
        Assert.Null(GetRelation(session.Engine, session.Graph, 1, 2));
    }

    [Fact]
    public void AddNpc_AfterLoadWithNonNpcNodes_DoesNotReuseExistingNode()
    {
        // E6-W3: после загрузки снапшота с не-NPC узлом (id 5), AddNpc не должен выдать id 5
        // и не должен молча унаследовать чужой узел. Счётчик id считается по ВСЕМ узлам графа.
        var session = new SimulationSession();
        session.AddNpc(); // id 1 (NPC)
        // Симулируем загрузку снапшота, где есть не-NPC узел с id 2.
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(1);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2)); // не-NPC узел (нет NpcState)
        var snapshot = RelationshipCore.Persistence.SnapshotMapper.Capture(engine);
        var restored = RelationshipCore.Persistence.SnapshotMapper.Restore(snapshot);

        session.ApplyRestored(restored, snapshot, path: null);

        // Следующий AddNpc должен выдать id 3 (макс NodeIds=2 → +1), а не 2 (макс Npcs=1 → +1).
        int newId = session.AddNpc();
        Assert.Equal(3, newId);
        // Узел 2 остаётся не-NPC, не перезаписан новым NPC.
        Assert.NotNull(session.Graph.GetNode(2));
        Assert.True(session.Engine.TryGetState(3, out _));
    }

    [Fact]
    public void AddNpc_GraphIdCollision_LeavesSessionUnchanged()
    {
        // A-02: коллизия EntityId в AddNpc бросает ArgumentException (AddNodeOrThrow) и не
        // оставляет частичной мутации — ни NPC в реестре движка, ни потреблённого _nextEntityId.
        var session = new SimulationSession();
        var strangerNode = new Node(1);
        session.Graph.AddNode(strangerNode); // чужой узел занимает первый свободный id

        Assert.Throws<ArgumentException>(() => session.AddNpc());

        // Сессия не изменилась: реестр пуст, чужой узел цел (по ссылке), число узлов прежнее.
        Assert.Empty(session.RegisteredNpcIds);
        Assert.Same(strangerNode, session.Graph.GetNode(1));
        Assert.Equal(1, session.Graph.Count);

        // Счётчик id не был потреблён ошибкой: после освобождения id следующий AddNpc выдаёт 1.
        Assert.True(session.Graph.RemoveNode(strangerNode));
        int retriedId = session.AddNpc();
        Assert.Equal(1, retriedId);
    }

    [Fact]
    public void RunScenario_Reset_ProducesIdenticalState()
    {
        // E1-W4: идемпотентный повторный запуск с reset даёт идентичное состояние.
        var session = new SimulationSession();
        session.AddNpc();
        session.AddNpc();
        session.AddAction();
        session.Actions.SetEffect(new ActionId(1), -0.8f);
        session.Engine.GetState(1).Appraisal.SetAttitude(1, 0.9f);
        // Конфигурируем _lastConfig через ResetPreservingConfig, чтобы reset-прогон откатился к нему.
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, -0.8f) },
            new[] { new AttitudeConfig(1, 1, 0.9f) },
            Array.Empty<PraiseConfig>(),
            // R4-A1: начальное отношение в конфиге, чтобы тест сравнивал два прогона
            // содержательного, а не вырожденного состояния.
            new[] { new InitialRelationConfig(1, 2, 0.4f, 0f, 0f, 0f) });

        var events = new[]
        {
            new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
        };

        var first = session.RunScenario(events, reset: true);
        float liking1 = GetLiking(session.Engine, session.Graph, 1, 2);

        var second = session.RunScenario(events, reset: true);
        float liking2 = GetLiking(session.Engine, session.Graph, 1, 2);

        Assert.True(first.Success);
        Assert.True(second.Success);
        Assert.Equal(liking1, liking2, precision: 5);
    }

    [Fact]
    public void RunScenario_Reset_PreservesInitialRelations()
    {
        // R4-A1: начальные отношения из конфига переживают RunScenario(reset: true).
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            new[] { new InitialRelationConfig(1, 2, 0.6f, 0f, 0f, 0f) });

        var result = session.RunScenario(Array.Empty<EventRow>(), reset: true);

        Assert.True(result.Success);
        var relation = GetRelation(session.Engine, session.Graph, 1, 2);
        Assert.NotNull(relation);
        Assert.Equal(0.6f, relation!.Liking, precision: 5);
    }

    [Fact]
    public void RunScenario_Reset_Twice_StillPreservesInitialRelations()
    {
        // R4-A1: два прогона подряд — отношение на месте и после второго
        // (ловит обнуление _lastConfig при внутреннем откате).
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            new[] { new InitialRelationConfig(1, 2, 0.6f, 0f, 0f, 0f) });

        session.RunScenario(Array.Empty<EventRow>(), reset: true);
        var second = session.RunScenario(Array.Empty<EventRow>(), reset: true);

        Assert.True(second.Success);
        var relation = GetRelation(session.Engine, session.Graph, 1, 2);
        Assert.NotNull(relation);
        Assert.Equal(0.6f, relation!.Liking, precision: 5);
    }

    [Fact]
    public void SampleEmotions_UsesInitialRelations()
    {
        // R4-A1: SampleEmotions(pointCount) строит движок из _lastConfig — начальное отношение
        // должно влиять на интенсивность эмоции (attitude к patient-NPC берётся из liking ребра).
        // effect = -1, liking = 0.6 → distress = avg(|attitude|, |effect|) = avg(0.6, 1) = 0.8.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, -1f) },
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            new[] { new InitialRelationConfig(1, 2, 0.6f, 0f, 0f, 0f) });

        session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred, Time = 0f },
            // Шаг в t=10 для другого NPC: задаёт maxTime сетки, не трогая часы NPC 1.
            new EventRow { PerceiverId = 2, AgentId = GameEvent.NoAgent, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred, Time = 10f },
        }, reset: true);

        var grid = session.SampleEmotions(11);
        var atZero = grid.Single(s => s.NpcId == 1 && s.Time == 0f);
        Assert.Equal(0.8f, atZero.Emotions[EmotionKind.Distress], precision: 4);
    }

    [Fact]
    public void ContinueScenario_AccumulatesState()
    {
        // E1-W4: «Продолжить» прогоняет события поверх накопленного состояния.
        var session = CreateSessionWithOneNpcAndAction();

        session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
        }, reset: true);
        var jsonAfterRun = SnapshotJson.Serialize(SnapshotMapper.Capture(session.Engine));

        session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 1f },
        }, reset: false);
        var jsonAfterContinue = SnapshotJson.Serialize(SnapshotMapper.Capture(session.Engine));

        Assert.NotEqual(jsonAfterRun, jsonAfterContinue);
    }

    [Fact]
    public void SampleEmotions_RegularGrid_ProducesRequestedPointCount()
    {
        // E6-W9: SampleEmotions(pointCount) возвращает ровно pointCount точек на регулярной сетке.
        var session = CreateSessionWithOneNpcAndAction();
        session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
            new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 2f },
        }, reset: true);

        var grid = session.SampleEmotions(10);
        Assert.Equal(10, grid.Count(s => s.NpcId == 1));
        Assert.Equal(0f, grid.Min(s => s.Time), precision: 5);
        Assert.Equal(2f, grid.Max(s => s.Time), precision: 5);
    }

    [Fact]
    public void SampleEmotions_ShowsExponentialDecayBetweenEvents()
    {
        // R4-B2: между событиями эмоция затухает по экспоненте e(t) = e0 · exp(-0.1·dt),
        // а не линейно. Событие в t=0 (distress = avg(0.8, 1) = 0.9 у NPC 1), пустой для NPC 1
        // шаг в t=10 задаёт maxTime сетки; 11 точек → времена 0..10 с шагом 1.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, -1f) },
            new[] { new AttitudeConfig(1, 1, 0.8f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
        session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 1, AgentId = GameEvent.NoAgent, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
            new EventRow { PerceiverId = 2, AgentId = GameEvent.NoAgent, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred, Time = 10f },
        }, reset: true);

        var grid = session.SampleEmotions(11);
        float At(float time) => grid.Single(s => s.NpcId == 1 && s.Time == time).Emotions[EmotionKind.Distress];
        float e0 = At(0f);
        float e5 = At(5f);
        float e10 = At(10f);

        // Отличие от прямой: exp(-x) выпукла, поэтому средняя точка кривой лежит НИЖЕ хорды
        // (кривая падает быстрее в начале). Линейная интерполяция дала бы e5 == (e0 + e10) / 2.
        Assert.True(e5 < (e0 + e10) / 2f, $"e5={e5} должна быть ниже линейной середины {(e0 + e10) / 2f}.");
        // Соответствие формуле затухания (статья, IV-A: decayRate = 0.1).
        Assert.Equal(e0 * MathF.Exp(-0.1f * 5f), e5, precision: 4);
        Assert.Equal(e0 * MathF.Exp(-0.1f * 10f), e10, precision: 4);
    }

    [Fact]
    public void SampleEmotions_IncludesNpcsThatPerceivedNothing()
    {
        // R4-B2: персонаж, не воспринимавший событий, присутствует в семплах со всеми нулями.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, -1f) },
            new[] { new AttitudeConfig(1, 1, 0.8f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
        session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 1, AgentId = GameEvent.NoAgent, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
            new EventRow { PerceiverId = 1, AgentId = GameEvent.NoAgent, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 2f },
        }, reset: true);

        var grid = session.SampleEmotions(5);

        // Sanity: у NPC 1 эмоции ненулевые — иначе тест прошёл бы вырожденно.
        Assert.Contains(grid, s => s.NpcId == 1 && s.Emotions[EmotionKind.Distress] > 0f);

        var npc2Samples = grid.Where(s => s.NpcId == 2).ToList();
        Assert.Equal(5, npc2Samples.Count);
        foreach (var sample in npc2Samples)
        {
            foreach (var kind in EmotionVector.AllKinds)
            {
                Assert.Equal(0f, sample.Emotions[kind]);
            }
        }
    }

    [Fact]
    public void Scenario_ObservationStep_RaisesSolidarity()
    {
        // R4-B1: шаг «Наблюдение» при конгруэнтных эмоциях (у обоих Joy) ПОВЫШАЕТ solidarity —
        // это единственный положительный источник solidarity (FromEmotionalCoincidence).
        // Эмоции наведены событиями без идентифицированного агента, чтобы причина эмоции
        // (NpcState.EmotionCauses) наблюдателя не указывала на выразителя (иначе рост подавляется по рис. 6).
        var session = CreateSessionWithCongruentEmotions();
        session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 1, AgentId = GameEvent.NoAgent, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
            new EventRow { PerceiverId = 2, AgentId = GameEvent.NoAgent, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred, Time = 0f },
        }, reset: true);
        float before = GetRelation(session.Engine, session.Graph, 1, 2)?.Solidarity ?? 0f;

        session.RunScenario(new[]
        {
            new EventRow { Kind = StepKind.Observation, PerceiverId = 1, PatientId = 2, Time = 1f },
        }, reset: false);
        float after = GetRelation(session.Engine, session.Graph, 1, 2)?.Solidarity ?? 0f;

        Assert.True(after > before, $"Solidarity должна вырасти: before={before}, after={after}.");
    }

    [Fact]
    public void Scenario_ObservationStep_IncongruentEmotions_LowersSolidarity()
    {
        // R4-B1: несовпадение эмоций (Joy у наблюдателя, Distress у выразителя) снижает solidarity.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, 0.9f), new ActionConfig(2, -0.9f) },
            new[] { new AttitudeConfig(1, 1, 0.9f), new AttitudeConfig(2, 2, 0.9f) },
            Array.Empty<PraiseConfig>(),
            // Стартовая solidarity > 0, иначе снижению неоткуда проявиться (кламп в 0).
            new[] { new InitialRelationConfig(1, 2, 0f, 0f, 0f, 0.5f) });
        session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 1, AgentId = GameEvent.NoAgent, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
            new EventRow { PerceiverId = 2, AgentId = GameEvent.NoAgent, ActionId = 2, PatientId = 2, Status = EventStatus.Occurred, Time = 0f },
        }, reset: true);
        float before = GetRelation(session.Engine, session.Graph, 1, 2)?.Solidarity ?? 0f;

        session.RunScenario(new[]
        {
            new EventRow { Kind = StepKind.Observation, PerceiverId = 1, PatientId = 2, Time = 1f },
        }, reset: false);
        float after = GetRelation(session.Engine, session.Graph, 1, 2)?.Solidarity ?? 0f;

        Assert.True(after < before, $"Solidarity должна снизиться: before={before}, after={after}.");
    }

    [Fact]
    public void Scenario_ObservationStep_OwnEmotionCausedByExpresser_NoSolidarityGain()
    {
        // R4-B1: сквозная проверка условия «not caused by j» (рис. 6) на уровне Session:
        // эмоция наблюдателя вызвана самим выразителем (agent = 2) — конгруэнтность не
        // начисляется, solidarity не растёт, несмотря на совпадающие Joy.
        var session = CreateSessionWithCongruentEmotions();
        session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
            new EventRow { PerceiverId = 2, AgentId = GameEvent.NoAgent, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred, Time = 0f },
        }, reset: true);
        float before = GetRelation(session.Engine, session.Graph, 1, 2)?.Solidarity ?? 0f;

        session.RunScenario(new[]
        {
            new EventRow { Kind = StepKind.Observation, PerceiverId = 1, PatientId = 2, Time = 1f },
        }, reset: false);
        float after = GetRelation(session.Engine, session.Graph, 1, 2)?.Solidarity ?? 0f;

        // Sanity: выразитель действительно в Joy — без этого тест прошёл бы вырожденно.
        Assert.True(session.Engine.GetState(2).Emotions[EmotionKind.Joy] > 0.1f);
        Assert.Equal(before, after, precision: 5);
    }

    /// <summary>Два NPC с установкой +0.9 к себе и действием +0.9: событие «пациент = сам» даёт Joy = avg(0.9, 0.9) = 0.9.</summary>
    private static SimulationSession CreateSessionWithCongruentEmotions()
    {
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, 0.9f) },
            new[] { new AttitudeConfig(1, 1, 0.9f), new AttitudeConfig(2, 2, 0.9f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
        return session;
    }

    [Fact]
    public void RunScenario_InformationTransfer_UpdatesFamiliarity()
    {
        // E7-T4: шаг InformationTransfer повышает familiarity слушателя к говорящему.
        var session = CreateSessionWithTwoNpcs();
        session.Engine.SetInitialRelation(2, 1, new SocialRelation(0f, 0f, 0.1f, 0f));

        // reset=false: не сбрасываем движок, чтобы сохранить начальное отношение, заданное напрямую.
        session.RunScenario(new[]
        {
            new EventRow { Kind = StepKind.InformationTransfer, PerceiverId = 1, PatientId = 2, Certainty = 0.5f, Time = 0f },
        }, reset: false);

        var relation = GetRelation(session.Engine, session.Graph, 2, 1);
        Assert.NotNull(relation);
        Assert.True(relation!.Familiarity > 0.1f, $"Familiarity = {relation.Familiarity} должна вырасти после передачи информации.");
    }

    [Fact]
    public void RunScenario_NoAgent_DoesNotCrash()
    {
        // E7-T4: событие с неизвестным агентом обрабатывается без исключений.
        var session = CreateSessionWithOneNpcAndAction();

        var result = session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 1, AgentId = GameEvent.NoAgent, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
        }, reset: true);

        Assert.True(result.Success);
    }

    [Fact]
    public void TryPerceive_InvalidPerceiver_ReturnsFalseWithoutException()
    {
        // E7-T4: TryPerceive не бросает исключение для несуществующего персонажа.
        var session = CreateSessionWithOneNpcAndAction();
        var evt = new GameEvent(1, new ActionId(1), 1, EventStatus.Occurred, 1f);

        bool ok = session.Engine.TryPerceive(999, evt, 0f, out string error);

        Assert.False(ok);
        Assert.NotEmpty(error);
    }

    [Fact]
    public async Task SaveToAsync_LoadFromAsync_RoundTrip_PreservesEvents()
    {
        // E7-T4: round-trip снапшота сохраняет события сценария (включая Status/Kind).
        var session = CreateSessionWithOneNpcAndAction();
        var events = new[]
        {
            new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Status = EventStatus.Prospective, Certainty = 0.7f, Time = 1f, Kind = StepKind.Observation },
        };

        using var tempFile = new TempFile();
        await session.SaveToAsync(tempFile.Path, events);

        var loaded = new SimulationSession();
        var result = await loaded.LoadFromAsync(tempFile.Path);

        Assert.True(result.Success);
        Assert.Single(result.Snapshot!.Events!);
        var restored = result.Snapshot.Events![0];
        Assert.Equal(EventStatus.Prospective, restored.Status);
        Assert.Equal(StepKind.Observation, restored.Kind);
        Assert.Equal(0.7f, restored.Certainty, precision: 5);
    }

    [Fact]
    public async Task LoadFromAsync_CorruptJson_LeavesSessionUnchanged()
    {
        // E5-W5: при ошибке загрузки состояние Session не меняется.
        var session = new SimulationSession();
        session.AddNpc();
        int beforeCount = session.Engine.RegisteredNpcIds.Count;

        using var tempFile = new TempFile();
        await File.WriteAllTextAsync(tempFile.Path, "{ это не JSON }");

        var result = await session.LoadFromAsync(tempFile.Path);

        Assert.False(result.Success);
        Assert.Equal(beforeCount, session.Engine.RegisteredNpcIds.Count);
    }

    [Fact]
    public async Task SaveToAsync_LoadFromAsync_RoundTrip()
    {
        var session = new SimulationSession();
        session.AddNpc();
        session.AddAction();
        session.Actions.SetEffect(new ActionId(1), 0.5f);

        using var tempFile = new TempFile();
        await session.SaveToAsync(tempFile.Path, Array.Empty<EventRow>());

        var loaded = new SimulationSession();
        var result = await loaded.LoadFromAsync(tempFile.Path);

        Assert.True(result.Success);
        Assert.Single(loaded.Engine.RegisteredNpcIds);
        Assert.Equal(0.5f, loaded.Actions.GetEffect(new ActionId(1)), precision: 5);
    }

    [Fact]
    public void SeedKnowledge_ThenRelay_DeliversRumorToListener()
    {
        // R5-A2: сквозная цепочка слухов — заложить знание источнику, передать получателю.
        // Получатель владеет знанием (с деградированной уверенностью) и имеет косвенное ребро.
        var session = CreateSessionWithTwoNpcs();
        var item = new KnowledgeItem(1, 2, new SocialRelation(0.7f, 0f, 0f, 0f), 1f, 1, 0f);

        Assert.True(session.SeedKnowledge(1, item, 0f));
        bool relayOk = session.Engine.RelayAndPerceive(1, 2, item, 0f, out bool accepted, new RumorParameters());

        Assert.True(relayOk);
        Assert.True(accepted);

        // Уверенность после одного хопа: 1.0 × 0.8 (HopDecay по умолчанию).
        var rumor = Assert.Single(session.Engine.RumorsOf(2));
        Assert.Equal(0.8f, rumor.Certainty, precision: 5);

        // Косвенное ребро «знание NPC 2: 1 → 2».
        var indirectEdge = session.Graph.GetIndirectEdges(session.Graph.GetNode(2)!)
            .SingleOrDefault(e => e.From.EntityId == 1 && e.To.EntityId == 2);
        Assert.NotNull(indirectEdge);
    }

    [Fact]
    public void RelayWithoutSeeding_Fails()
    {
        // R5-A2: правило владения (ADR-006, E2-B6) — намеренное: без закладки знания
        // источнику передача отклоняется.
        var session = CreateSessionWithTwoNpcs();
        var item = new KnowledgeItem(1, 2, new SocialRelation(0.7f, 0f, 0f, 0f), 1f, 1, 0f);

        bool relayOk = session.Engine.RelayAndPerceive(1, 2, item, 0f, out bool accepted, new RumorParameters());

        Assert.False(relayOk);
        Assert.False(accepted);
        Assert.Empty(session.Engine.RumorsOf(2));
    }

    [Fact]
    public void SeedKnowledge_ActionKnowledge_ThenRelay_ProducesEmotionInListener()
    {
        // R5-A2: цепочка для знания о действии — у получателя появляется ненулевая эмоция
        // (ADR-009: слух о действии порождает Occurred с уверенностью слуха).
        var session = new SimulationSession();
        session.AddNpc(); // 1 — источник и агент
        session.AddNpc(); // 2 — пациент
        session.AddNpc(); // 3 — получатель
        session.AddAction();
        session.Actions.SetEffect(new ActionId(1), -1f);
        // Эмоция требует ненулевого attitude получателя к пациенту (ветка desirability).
        session.Engine.SetInitialRelation(3, 2, new SocialRelation(0.8f, 0f, 0f, 0f));

        var item = new KnowledgeItem(1, 2, new ActionKnowledge(1, 1, 2), 1f, 1, 0f);

        Assert.True(session.SeedKnowledge(1, item, 0f));
        bool relayOk = session.Engine.RelayAndPerceive(1, 3, item, 0f, out bool accepted, new RumorParameters());

        Assert.True(relayOk);
        Assert.True(accepted);
        Assert.True(session.Engine.GetState(3).Emotions[EmotionKind.Distress] > 0f);
    }

    [Fact]
    public void RelayResult_ReportsActualDegradedCertainty()
    {
        // R5-B1: отчёт о передаче возвращает фактическую уверенность из хранилища получателя
        // (0.8 при HopDecay=0.8 и исходной 1.0), а не пересчитанное в UI значение.
        var session = CreateSessionWithTwoNpcs();
        var item = new KnowledgeItem(1, 2, new SocialRelation(0.7f, 0f, 0f, 0f), 1f, 1, 0f);
        Assert.True(session.SeedKnowledge(1, item, 0f));

        bool relayOk = session.RelayRumor(1, 2, item, 0f, out bool accepted, out float? resultingCertainty);

        Assert.True(relayOk);
        Assert.True(accepted);
        Assert.NotNull(resultingCertainty);
        Assert.Equal(0.8f, resultingCertainty!.Value, precision: 5);
    }

    [Fact]
    public void RelayRumor_AcceptedButImmediatelyEvicted_ResultingCertaintyIsNull()
    {
        // Г4 (группа Б): достижимость комбинации accepted == true при resultingCertainty == null
        // через реальный путь. Лимит — 1 слух на NPC; у слушателя уже есть запись о паре Y
        // со временем 10. Передаваемый слух X получает время 0, принимается (знания о паре X
        // у слушателя нет — принятие безусловно), список становится длиной 2, и
        // EvictOldestRumorsIfNeeded вытесняет запись с наименьшим временем — то есть X.
        var session = new SimulationSession();
        session.AddNpc(); // 1 — рассказчик и источник отношения X
        session.AddNpc(); // 2 — слушатель и цель отношения X
        session.AddNpc(); // 3 — источник отношения Y
        session.AddNpc(); // 4 — цель отношения Y
        session.Engine.MaxRumorsPerNpc = 1;

        // У слушателя уже есть запись о паре Y (3→4) со временем 10.
        var itemY = new KnowledgeItem(3, 4, new SocialRelation(0.5f, 0f, 0f, 0f), 1f, sourceId: 2, time: 10f);
        Assert.True(session.Engine.ReceiveRumor(2, itemY, 10f));

        // Рассказчик владеет знанием о паре X (1→2).
        var itemX = new KnowledgeItem(1, 2, new SocialRelation(0.7f, 0f, 0f, 0f), 1f, sourceId: 1, time: 5f);
        Assert.True(session.SeedKnowledge(1, itemX, 5f));

        // Передача X слушателю со временем 0: принимается и тут же вытесняется.
        bool relayOk = session.RelayRumor(1, 2, itemX, 0f, out bool accepted, out float? resultingCertainty);

        Assert.True(relayOk);
        Assert.True(accepted);
        Assert.Null(resultingCertainty);
    }

    [Fact]
    public void SeedKnowledge_UnknownOwner_ReturnsFalseWithoutException()
    {
        // R5-A2: незарегистрированный владелец — false, а не исключение из ReceiveRumor.
        var session = CreateSessionWithTwoNpcs();
        var item = new KnowledgeItem(1, 2, new SocialRelation(0.7f, 0f, 0f, 0f), 1f, 1, 0f);

        Assert.False(session.SeedKnowledge(99, item, 0f));
    }

    [Fact]
    public void RunScenario_ZeroAttitudeAndPraise_ProducesDiagnostic()
    {
        // R6-B1: у воспринимающего attitude к пациенту и praise действия оба нулевые —
        // прогон законно даёт нулевые эмоции, и диагностика обязана это объяснить.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f), new NpcConfig(3, 0f, 0f) },
            new[] { new ActionConfig(1, -0.8f) },
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());

        var result = session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 3, AgentId = 1, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred, Time = 0f },
        }, reset: true);

        Assert.True(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Contains("Шаг 1", diagnostic);
        Assert.Contains("персонаж 3", diagnostic);
        Assert.Contains("attitude(3→2) = 0", diagnostic);
        Assert.Contains("praise(3, действие 1) = 0", diagnostic);
        Assert.Contains("не отреагировал", diagnostic);
    }

    [Fact]
    public void RunScenario_NonZeroPraise_ProducesNoWarning()
    {
        // R6-B1: нулевой только attitude — информационная строка, а не предупреждение:
        // ветка атрибуции работает (praise ненулевой), эмоция возникает законно.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f), new NpcConfig(3, 0f, 0f) },
            new[] { new ActionConfig(1, -0.8f) },
            Array.Empty<AttitudeConfig>(),
            new[] { new PraiseConfig(3, 1, -0.5f) },
            Array.Empty<InitialRelationConfig>());

        var result = session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 3, AgentId = 1, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred, Time = 0f },
        }, reset: true);

        Assert.True(result.Success);
        Assert.True(session.Engine.GetState(3).Emotions[EmotionKind.Reproach] > 0f); // ветка атрибуции сработала
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Contains("attitude(3→2) = 0", diagnostic);
        Assert.Contains("информация", diagnostic);
        Assert.DoesNotContain("не отреагировал", diagnostic);
    }

    [Fact]
    public void RunScenario_AllEmotionsNonZero_DiagnosticsEmpty()
    {
        // R6-B1: обе ветки оценки ненулевые — эмоции возникают, диагностика пуста.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f), new NpcConfig(3, 0f, 0f) },
            new[] { new ActionConfig(1, -0.8f) },
            Array.Empty<AttitudeConfig>(),
            new[] { new PraiseConfig(3, 1, -0.5f) },
            new[] { new InitialRelationConfig(3, 2, 0.8f, 0f, 0f, 0f) });

        var result = session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 3, AgentId = 1, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred, Time = 0f },
        }, reset: true);

        Assert.True(result.Success);
        Assert.True(session.Engine.GetState(3).Emotions[EmotionKind.Distress] > 0f);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void RunScenario_ThenRelayFromWitness_Succeeds()
    {
        // R6-A1: персонаж, воспринявший событие в прогоне сценария, владеет знанием
        // из первых рук и передаёт слух без предварительной закладки (правило владения
        // ADR-006 не ослаблено — у очевидца знание появилось законно).
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[]
            {
                new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f),
                new NpcConfig(3, 0f, 0f), new NpcConfig(4, 0f, 0f),
            },
            new[] { new ActionConfig(1, -0.8f) },
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());

        var result = session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 3, AgentId = 1, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred, Time = 0f },
        }, reset: true);
        Assert.True(result.Success);

        bool relayOk = session.Engine.RelayRumor(3, 4, 1, 2, typeof(ActionKnowledge), 1f);

        Assert.True(relayOk);
        var stored = Assert.Single(session.Engine.RumorsOf(4));
        Assert.Equal(0.8f, stored.Certainty, precision: 5);
        Assert.Equal(3, stored.SourceId);
    }

    private static SimulationSession CreateSessionWithOneNpcAndAction()
    {
        var session = new SimulationSession();
        session.AddNpc();
        session.AddAction();
        session.Actions.SetEffect(new ActionId(1), -1f);
        session.Engine.GetState(1).Appraisal.SetAttitude(1, 0.8f);
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f) },
            new[] { new ActionConfig(1, -1f) },
            new[] { new AttitudeConfig(1, 1, 0.8f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
        return session;
    }

    private static SimulationSession CreateSessionWithTwoNpcs()
    {
        var session = new SimulationSession();
        session.AddNpc();
        session.AddNpc();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
        return session;
    }

    private static SocialRelation? GetRelation(SocialDynamicsEngine engine, DeepGraph graph, int from, int to)
    {
        var fromNode = graph.GetNode(from);
        var toNode = graph.GetNode(to);
        if (fromNode is null || toNode is null)
        {
            return null;
        }

        return graph.GetEdge<SocialRelation>(fromNode, toNode)?.Relationship as SocialRelation;
    }

    private static float GetLiking(SocialDynamicsEngine engine, DeepGraph graph, int from, int to)
    {
        var fromNode = graph.GetNode(from);
        var toNode = graph.GetNode(to);
        if (fromNode is null || toNode is null)
        {
            return 0f;
        }

        return graph.GetEdge<SocialRelation>(fromNode, toNode)?.Relationship is SocialRelation rel
            ? rel.Liking
            : 0f;
    }

    private sealed class TempFile : IDisposable
    {
        public string Path { get; }
        public TempFile() => Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.IO.Path.GetRandomFileName() + ".json");
        public void Dispose()
        {
            try { if (File.Exists(Path)) File.Delete(Path); } catch { /* игнор */ }
        }
    }
}
