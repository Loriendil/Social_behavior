using RelationshipCore.Dynamics;
using RelationshipCore.Persistence;
using RelationshipSimulator;

namespace RelationshipSimulator.Tests;

/// <summary>
/// Целостность состояния сессии (TASK_implementation_state_integrity_rev1.md):
/// временная выборка графика без будущего состояния (§4), атомарность неуспешного
/// прогона (§8), baseline replay после загрузки и продолжения (§7.2).
/// </summary>
public class SessionIntegrityTests
{
    /// <summary>
    /// Стенд: NPC 1 и 2; действие 1 с effect=-1 (Distress), действие 2 с effect=+1 (Joy);
    /// attitude персонажа 1 к себе 0.8 → интенсивность av(0.8, 1) = 0.9 при certainty=1.
    /// </summary>
    private static SimulationSession CreateStand()
    {
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, -1f), new ActionConfig(2, 1f) },
            new[] { new AttitudeConfig(1, 1, 0.8f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
        return session;
    }

    private static EventRow DistressEvent(float time) => new()
    {
        PerceiverId = 1,
        AgentId = GameEvent.NoAgent,
        ActionId = 1,
        PatientId = 1,
        Status = EventStatus.Occurred,
        Time = time,
    };

    private static EventRow JoyEvent(float time) => new()
    {
        PerceiverId = 1,
        AgentId = GameEvent.NoAgent,
        ActionId = 2,
        PatientId = 1,
        Status = EventStatus.Occurred,
        Time = time,
    };

    private static string CaptureJson(SimulationSession session) =>
        SnapshotJson.Serialize(SnapshotMapper.Capture(session.Engine));

    // ==================== §4: график эмоций ====================

    [Fact]
    public void SampleEmotions_MultipleEmotionChanges_DoesNotExposeFutureState()
    {
        // Исходный симптом §3: Distress=0.9 в t=0, затем Joy=0.9 в t=2; прежний
        // SampleEmotions(3) возвращал во всех точках конечное состояние (Distress=0.736858,
        // Joy=0.9), включая t=0.
        var session = CreateStand();
        session.RunScenario(new[] { DistressEvent(0f), JoyEvent(2f) }, reset: true);

        var grid = session.SampleEmotions(3);
        float Distress(float t) => grid.Single(s => s.NpcId == 1 && s.Time == t).Emotions[EmotionKind.Distress];
        float Joy(float t) => grid.Single(s => s.NpcId == 1 && s.Time == t).Emotions[EmotionKind.Joy];

        // t=0: только первое событие применено.
        Assert.Equal(0.9f, Distress(0f), precision: 4);
        Assert.Equal(0f, Joy(0f), precision: 5);

        // t=1: будущее событие (t=2) ещё не произошло; Distress затухла экспоненциально.
        Assert.Equal(0.9f * MathF.Exp(-0.1f), Distress(1f), precision: 4);
        Assert.Equal(0f, Joy(1f), precision: 5);

        // t=2: состояние после второго момента.
        Assert.Equal(0.9f * MathF.Exp(-0.2f), Distress(2f), precision: 4);
        Assert.Equal(0.9f, Joy(2f), precision: 4);
    }

    [Fact]
    public void SampleEmotions_PointAtMoment_UsesCompletedInteractionStep()
    {
        // §4.2/§4.3: точка на времени момента видит его ЗАВЕРШЁННЫМ (оба события момента
        // применены), предыдущая точка — нет; середина момента не сэмплируется.
        var session = CreateStand();
        session.RunScenario(new[] { DistressEvent(1f), JoyEvent(1f) }, reset: true);

        var grid = session.SampleEmotions(3); // точки t = 0, 0.5, 1
        float Distress(float t) => grid.Single(s => s.NpcId == 1 && s.Time == t).Emotions[EmotionKind.Distress];
        float Joy(float t) => grid.Single(s => s.NpcId == 1 && s.Time == t).Emotions[EmotionKind.Joy];

        Assert.Equal(0f, Distress(0f), precision: 5);
        Assert.Equal(0f, Joy(0f), precision: 5);
        Assert.Equal(0f, Distress(0.5f), precision: 5);
        Assert.Equal(0f, Joy(0.5f), precision: 5);
        Assert.Equal(0.9f, Distress(1f), precision: 4);
        Assert.Equal(0.9f, Joy(1f), precision: 4);
    }

    [Fact]
    public void SampleEmotions_DoesNotMutateLiveEngine()
    {
        var session = CreateStand();
        session.RunScenario(new[] { DistressEvent(0f), JoyEvent(2f) }, reset: true);

        string before = CaptureJson(session);
        session.SampleEmotions(20);
        string after = CaptureJson(session);

        Assert.Equal(before, after);
    }

    // ==================== §5.1 / §8: валидация и атомарность ====================

    [Fact]
    public void RunScenario_OccurredWithZeroCertainty_ReturnsErrorWithoutMutation()
    {
        // Исходный симптом §3: RunScenario с Occurred + Certainty=0 выбрасывал
        // ArgumentOutOfRangeException. Теперь — понятная ошибка до начала прогона,
        // состояние не меняется.
        var session = CreateStand();
        string before = CaptureJson(session);

        var result = session.RunScenario(new[]
        {
            new EventRow
            {
                PerceiverId = 1,
                AgentId = GameEvent.NoAgent,
                ActionId = 1,
                PatientId = 1,
                Status = EventStatus.Occurred,
                Certainty = 0f,
                Time = 0f,
            },
        }, reset: false);

        Assert.False(result.Success);
        Assert.Contains("Строка 1", result.Error);
        Assert.Contains("Certainty", result.Error);
        Assert.Equal(before, CaptureJson(session));
        Assert.Empty(session.SampleEmotions());
        Assert.Equal(0, session.ReplayEventCount);
    }

    [Fact]
    public void RunScenario_InvalidSecondEvent_LeavesStateUntouched()
    {
        // Исходный симптом §3: первое валидное событие давало Distress=0.9, второе содержало
        // неизвестного NPC: Success=false, но эмоция первого события оставалась.
        var session = CreateStand();
        var first = session.RunScenario(new[] { DistressEvent(0f) }, reset: true);
        Assert.True(first.Success);
        string afterFirst = CaptureJson(session);
        int samplesAfterFirst = session.SampleEmotions().Count;

        var result = session.RunScenario(new[]
        {
            DistressEvent(1f),
            new EventRow
            {
                PerceiverId = 1,
                AgentId = GameEvent.NoAgent,
                ActionId = 1,
                PatientId = 99, // не существует
                Status = EventStatus.Occurred,
                Time = 2f,
            },
        }, reset: false);

        Assert.False(result.Success);
        Assert.Contains("Строка 2", result.Error);
        Assert.Contains("PatientId = 99", result.Error);
        // Полный snapshot и samples — как до вызова.
        Assert.Equal(afterFirst, CaptureJson(session));
        Assert.Equal(samplesAfterFirst, session.SampleEmotions().Count);
        Assert.Equal(1, session.ReplayEventCount);

        // Следующий успешный Continue не дублирует события (§8.5).
        var continued = session.RunScenario(new[] { JoyEvent(2f) }, reset: false);
        Assert.True(continued.Success);
        Assert.Equal(2, session.ReplayEventCount);
    }

    [Fact]
    public void RunScenario_ErrorInSecondMoment_DoesNotApplyAccumulatedDelta()
    {
        // §8.4: ошибка во втором моменте не применяет накопленную дельту первого —
        // состояние остаётся ровно пред-прогонным.
        var session = CreateStand();
        string before = CaptureJson(session);

        var result = session.RunScenario(new[]
        {
            // Первый момент — валидное событие с агентом 2 (дельта отношения копится в шаге).
            new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
            // Второй момент — ошибка валидации ещё до начала обработки.
            new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Certainty = 0f, Time = 5f },
        }, reset: false);

        Assert.False(result.Success);
        Assert.Equal(before, CaptureJson(session));
        Assert.Null(session.Engine.GetCurrentRelation(1, 2));
        Assert.Equal(0, session.ReplayEventCount);
    }

    [Fact]
    public void RunScenario_UnknownObserver_RejectedWithRowNumber()
    {
        // Наблюдение за несуществующим NPC: наблюдаемый обязан быть зарегистрирован.
        var session = CreateStand();

        var result = session.RunScenario(new[]
        {
            new EventRow { Kind = StepKind.Observation, PerceiverId = 1, PatientId = 99, Time = 0f },
        }, reset: false);

        Assert.False(result.Success);
        Assert.Contains("Строка 1", result.Error);
        Assert.Contains("PatientId = 99", result.Error);
        Assert.Contains("наблюдаемый", result.Error);
    }

    // ==================== TASK_pre_stageC_hardening_rev1.md ====================

    [Fact]
    public void RunScenario_ObjectPerceptionZeroAttitude_ProducesDiagnostic()
    {
        // C5 аудита: нулевое attitude при встрече с объектом должно объясняться диагностикой,
        // а не показывать нули без причины (ADR-013, п. 8).
        var session = CreateStand();

        var result = session.RunScenario(new[]
        {
            new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 2, Time = 0f },
        }, reset: false);

        Assert.True(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Contains("attitude(1→2) = 0", diagnostic);
        Assert.Contains("не отреагировал", diagnostic);
    }

    [Fact]
    public void RunScenario_ObjectPerceptionSubthreshold_ProducesGateDiagnostic()
    {
        // C5 аудита: подпороговый потенциал Attraction виден в диагностике с порогом.
        var session = CreateStand();
        session.Engine.SetInitialRelation(1, 2, new SocialRelation(liking: 0.15f, 0f, 0f, 0f));

        var result = session.RunScenario(new[]
        {
            new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 2, Time = 0f },
        }, reset: false);

        Assert.True(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Contains("порог", diagnostic);
        Assert.Contains("0.15", diagnostic);
    }

    [Fact]
    public void RemoveAction_ClearsLiveNpcAppraisalPraise_NotJustConfig()
    {
        var session = CreateStand();
        session.Engine.GetState(1).Appraisal.SetPraise(new ActionId(1), -0.7f);

        Assert.True(session.RemoveAction(1));

        Assert.Equal(0f, session.Engine.GetState(1).Appraisal.GetPraise(new ActionId(1)));
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
            SnapshotJson.Serialize(SnapshotMapper.Capture(session.Engine))));
        Assert.Equal(0f, restored.Engine.GetState(1).Appraisal.GetPraise(new ActionId(1)));
    }

    [Fact]
    public void RemoveNpc_TargetAttitude_DoesNotResurrectOnResetRun()
    {
        // C6 аудита: attitude к удалённому NPC вычищается не только из движка, но и из конфига.
        var session = CreateStand();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, -1f) },
            new[] { new AttitudeConfig(1, 2, 0.8f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());

        Assert.True(session.RemoveNpc(2));
        var result = session.RunScenario(Array.Empty<EventRow>(), reset: true);

        Assert.True(result.Success);
        Assert.Equal(0f, session.Engine.GetState(1).Appraisal.GetAttitude(2));
    }

    [Fact]
    public void RemoveObject_TargetAttitude_DoesNotResurrectOnResetRun()
    {
        // C6 аудита: reset-прогон не восстанавливает attitude к удалённому объекту.
        var session = CreateStand();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f) },
            new[] { new ActionConfig(1, -1f) },
            new[] { new AttitudeConfig(1, 100, 0.8f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            objects: new[] { 100 });

        Assert.True(session.RemoveObject(100));
        var result = session.RunScenario(Array.Empty<EventRow>(), reset: true);

        Assert.True(result.Success);
        Assert.Equal(0f, session.Engine.GetState(1).Appraisal.GetAttitude(100));
    }

    [Fact]
    public void ResetPreservingConfig_PreservesThresholdsMaxRumorsAndExpressionFilter()
    {
        // C7 аудита: Thresholds, MaxRumorsPerNpc и ExpressionFilter — параметры движка,
        // а не таблиц, поэтому ResetPreservingConfig их не стирает.
        var session = CreateStand();
        session.Engine.Thresholds = new EmotionThresholds(activation: 0.35f, saturation: 0.8f);
        session.Engine.MaxRumorsPerNpc = 7;
        session.Engine.GetState(1).ExpressionFilter = ExpressionFilters.Suppress(EmotionKind.Fear);

        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, -1f), new ActionConfig(2, 1f) },
            new[] { new AttitudeConfig(1, 1, 0.8f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());

        Assert.Equal(0.35f, session.Engine.Thresholds.Activation, precision: 5);
        Assert.Equal(0.8f, session.Engine.Thresholds.Saturation, precision: 5);
        Assert.Equal(7, session.Engine.MaxRumorsPerNpc);
        var filter = Assert.IsType<SuppressExpressionFilter>(session.Engine.GetState(1).ExpressionFilter);
        Assert.Equal(new[] { EmotionKind.Fear }, filter.Kinds);
    }

    [Fact]
    public void ReplayEvents_BuildFromConfig_PreservesEngineThresholds()
    {
        // C7 аудита: replay из конфигурации использует тот же порог, что и живой движок.
        var session = CreateStand();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f) },
            new[] { new ActionConfig(1, -1f) },
            new[] { new AttitudeConfig(1, 1, 0.5f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
        session.Engine.Thresholds = new EmotionThresholds(activation: 0.8f, saturation: 1f);
        var events = new[] { DistressEvent(0f) };
        Assert.True(session.RunScenario(events, reset: false).Success);
        Assert.Equal(0f, session.Engine.GetState(1).Emotions[EmotionKind.Distress]);

        var grid = session.SampleEmotions(5);

        var sample = Assert.Single(grid, s => s.NpcId == 1 && s.Time == 0f);
        Assert.Equal(0f, sample.Emotions[EmotionKind.Distress]);
    }

    // ==================== §7.2: baseline replay после загрузки ====================
    [Fact]
    public async Task Load_ThenContinue_ThenSampleEmotions_MatchesLiveEngine()
    {
        // Исходный симптом §3: LoadFromAsync → RunScenario(reset:false) менял движок, но
        // SampleEmotions падал — replay строился из пустого конфига без NPC. Теперь replay
        // идёт от загруженного baseline и совпадает с живым движком в конечной точке.
        var session = CreateStand();
        var initialEvents = new[] { DistressEvent(0f) };
        var runResult = session.RunScenario(initialEvents, reset: true);
        Assert.True(runResult.Success);

        using var tempFile = new TempFile();
        await session.SaveToAsync(tempFile.Path, initialEvents);

        var loaded = new SimulationSession();
        var loadResult = await loaded.LoadFromAsync(tempFile.Path);
        Assert.True(loadResult.Success, loadResult.Error);

        // До новых событий после загрузки график пуст (предысторию не выдумываем, §7.2.3).
        Assert.Empty(loaded.SampleEmotions(5));

        var continued = loaded.RunScenario(new[] { JoyEvent(2f) }, reset: false);
        Assert.True(continued.Success);

        var grid = loaded.SampleEmotions(5);
        Assert.NotEmpty(grid);
        // Сетка начинается со времени baseline (0 здесь), а конечная точка — t=2.
        float tEnd = grid.Max(s => s.Time);
        Assert.Equal(2f, tEnd, precision: 5);

        // Конечная точка графика совпадает с живым движком, доведённым decay до того же момента.
        loaded.Engine.AdvanceTo(tEnd);
        foreach (var kind in EmotionVector.AllKinds)
        {
            float charted = grid.Single(s => s.NpcId == 1 && s.Time == tEnd).Emotions[kind];
            float live = loaded.Engine.GetState(1).Emotions[kind];
            Assert.Equal(live, charted, precision: 4);
        }
    }

    [Fact]
    public async Task Load_TwoContinues_AccumulateFromSameBaseline()
    {
        // §7.2.5: повторные Continue накапливают события от того же baseline;
        // график совпадает с живым движком после каждого Continue.
        var session = CreateStand();
        var initialEvents = new[] { DistressEvent(0f) };
        session.RunScenario(initialEvents, reset: true);

        using var tempFile = new TempFile();
        await session.SaveToAsync(tempFile.Path, initialEvents);

        var loaded = new SimulationSession();
        Assert.True((await loaded.LoadFromAsync(tempFile.Path)).Success);

        Assert.True(loaded.RunScenario(new[] { JoyEvent(2f) }, reset: false).Success);
        Assert.True(loaded.RunScenario(new[] { DistressEvent(4f) }, reset: false).Success);
        Assert.Equal(2, loaded.ReplayEventCount); // по одной копии на прогон

        var grid = loaded.SampleEmotions(9);
        float tEnd = grid.Max(s => s.Time);
        Assert.Equal(4f, tEnd, precision: 5);

        loaded.Engine.AdvanceTo(tEnd);
        foreach (var kind in EmotionVector.AllKinds)
        {
            float charted = grid.Single(s => s.NpcId == 1 && s.Time == tEnd).Emotions[kind];
            float live = loaded.Engine.GetState(1).Emotions[kind];
            Assert.Equal(live, charted, precision: 4);
        }

        // Промежуточная точка t=2 — состояние после ПЕРВОГО Continue, без влияния второго:
        // Joy=0.9, Distress — от загруженного 0.9, затухшая до t=2.
        var atTwo = grid.Single(s => s.NpcId == 1 && s.Time == 2f);
        Assert.Equal(0.9f, atTwo.Emotions[EmotionKind.Joy], precision: 4);
        Assert.Equal(0.9f * MathF.Exp(-0.2f), atTwo.Emotions[EmotionKind.Distress], precision: 4);
    }

    [Fact]
    public async Task Load_ThenResetRun_UsesEditedTablesNotLoadedState()
    {
        // §7.2.1/§14: обычный reset после load по-прежнему считает из конфигурации таблиц,
        // а не из загруженного снапшота. Таблицы после загрузки отредактированы — это
        // моделируется явным ResetPreservingConfig с новым составом (так делает окно).
        var session = CreateStand();
        var initialEvents = new[] { DistressEvent(0f) };
        session.RunScenario(initialEvents, reset: true);

        using var tempFile = new TempFile();
        await session.SaveToAsync(tempFile.Path, initialEvents);

        var loaded = new SimulationSession();
        Assert.True((await loaded.LoadFromAsync(tempFile.Path)).Success);
        Assert.Contains(1, loaded.RegisteredNpcIds);

        // «Отредактированные таблицы»: другой состав персонажей и другое действие.
        loaded.ResetPreservingConfig(
            new[] { new NpcConfig(7, 0f, 0f) },
            new[] { new ActionConfig(3, 1f) },
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());

        var result = loaded.RunScenario(Array.Empty<EventRow>(), reset: true);

        Assert.True(result.Success);
        Assert.Equal(new[] { 7 }, loaded.RegisteredNpcIds); // загруженные NPC не воскресли
        Assert.Equal(1f, loaded.Actions.GetEffect(new ActionId(3)), precision: 5);
        Assert.Empty(loaded.SampleEmotions(5)); // replay очищен: ни загруженных, ни новых событий
    }

    // ==================== TASK_continue_after_load_events_rev1.md: идемпотентное «Продолжить» ====================

    [Fact]
    public async Task Load_ContinueWithUnchangedTable_AppliesNothing()
    {
        // Дефект: после загрузки «Продолжить» с нетронутой таблицей применял загруженные
        // события заново (отношения сдвигались повторно). Теперь — честный no-op.
        var session = CreateStand();
        var initialEvents = new[] { DistressEvent(0f), JoyEvent(2f) };
        session.RunScenario(initialEvents, reset: true);

        using var tempFile = new TempFile();
        await session.SaveToAsync(tempFile.Path, initialEvents);

        var loaded = new SimulationSession();
        Assert.True((await loaded.LoadFromAsync(tempFile.Path)).Success);
        string loadedJson = CaptureJson(loaded);

        // Таблица после загрузки содержит те же события — именно её и получает «Продолжить».
        var table = initialEvents;
        var result = loaded.RunScenario(table, reset: false);

        Assert.True(result.Success);
        Assert.Equal(2, result.SkippedCount);
        Assert.Equal(0, loaded.ReplayEventCount);
        Assert.Equal(loadedJson, CaptureJson(loaded)); // побитово то же состояние
        Assert.Empty(loaded.SampleEmotions(5)); // replay пуст: новых событий не применялось
    }

    [Fact]
    public async Task Load_ContinueWithAppendedRow_AppliesOnlyNew()
    {
        var session = CreateStand();
        var initialEvents = new[] { DistressEvent(0f) };
        session.RunScenario(initialEvents, reset: true);

        using var tempFile = new TempFile();
        await session.SaveToAsync(tempFile.Path, initialEvents);

        var loaded = new SimulationSession();
        Assert.True((await loaded.LoadFromAsync(tempFile.Path)).Success);

        // Таблица = загруженная строка + новая; примениться обязана только новая.
        var table = new[] { DistressEvent(0f), JoyEvent(2f) };
        var result = loaded.RunScenario(table, reset: false);

        Assert.True(result.Success);
        Assert.Equal(1, result.SkippedCount);
        Assert.Equal(1, loaded.ReplayEventCount);

        // Эмоция нового события применилась ровно один раз: Joy = 0.9 (не дублирована).
        Assert.Equal(0.9f, loaded.Engine.GetState(1).Emotions[EmotionKind.Joy], precision: 4);
        // Отношение к агенту 2 не возникло повторно: Distress-события с NoAgent-агентами
        // отношений не создают, а Joy применён один раз — критерий «ровно один раз» для
        // сдвига отношений проверяется тестом ..._EachAppliesOnlyItsDelta ниже.
        var grid = loaded.SampleEmotions(5);
        float tEnd = grid.Max(s => s.Time);
        loaded.Engine.AdvanceTo(tEnd);
        foreach (var kind in EmotionVector.AllKinds)
        {
            Assert.Equal(loaded.Engine.GetState(1).Emotions[kind],
                grid.Single(s => s.NpcId == 1 && s.Time == tEnd).Emotions[kind], precision: 4);
        }
    }

    [Fact]
    public async Task Load_TwoContinues_EachAppliesOnlyItsDelta()
    {
        var session = CreateStand();
        var initialEvents = new[] { DistressEvent(0f) };
        session.RunScenario(initialEvents, reset: true);

        using var tempFile = new TempFile();
        await session.SaveToAsync(tempFile.Path, initialEvents);

        var loaded = new SimulationSession();
        Assert.True((await loaded.LoadFromAsync(tempFile.Path)).Success);

        var first = loaded.RunScenario(new[] { DistressEvent(0f), JoyEvent(2f) }, reset: false);
        Assert.True(first.Success);
        Assert.Equal(1, first.SkippedCount);

        // Второе «Продолжить»: таблица = загруженная + обе новые; применяется только вторая новая.
        var second = loaded.RunScenario(new[] { DistressEvent(0f), JoyEvent(2f), DistressEvent(4f) }, reset: false);
        Assert.True(second.Success);
        Assert.Equal(2, second.SkippedCount);
        Assert.Equal(2, loaded.ReplayEventCount); // по одной копии на каждое новое событие
    }

    [Fact]
    public async Task Load_EditLoadedRow_AppliesFromMismatchOnward()
    {
        // Документированное поведение префикса: правка загруженной строки обрывает префикс —
        // отредактированная строка и все следующие применяются.
        var session = CreateStand();
        var initialEvents = new[] { DistressEvent(0f), JoyEvent(2f) };
        session.RunScenario(initialEvents, reset: true);

        using var tempFile = new TempFile();
        await session.SaveToAsync(tempFile.Path, initialEvents);

        var loaded = new SimulationSession();
        Assert.True((await loaded.LoadFromAsync(tempFile.Path)).Success);

        // Пользователь отредактировал вторую строку (время 2 → 3).
        var edited = new[] { DistressEvent(0f), JoyEvent(3f) };
        var result = loaded.RunScenario(edited, reset: false);

        Assert.True(result.Success);
        Assert.Equal(1, result.SkippedCount); // совпала только первая строка
        Assert.Equal(1, loaded.ReplayEventCount);
    }

    [Fact]
    public async Task Load_ThenReset_AppliesWholeTableFromConfig()
    {
        // Семантика reset не изменена: «Запустить сценарий» применяет всю таблицу целиком,
        // пропуск префикса не выполняется.
        var session = CreateStand();
        var initialEvents = new[] { DistressEvent(0f) };
        session.RunScenario(initialEvents, reset: true);

        using var tempFile = new TempFile();
        await session.SaveToAsync(tempFile.Path, initialEvents);

        var loaded = new SimulationSession();
        Assert.True((await loaded.LoadFromAsync(tempFile.Path)).Success);

        // «Отредактированные таблицы» после загрузки (так делает окно перед reset-прогоном).
        loaded.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, -1f), new ActionConfig(2, 1f) },
            new[] { new AttitudeConfig(1, 1, 0.8f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());

        var result = loaded.RunScenario(initialEvents, reset: true);

        Assert.True(result.Success);
        Assert.Equal(0, result.SkippedCount);
        Assert.Equal(1, loaded.ReplayEventCount);
        Assert.Equal(0.9f, loaded.Engine.GetState(1).Emotions[EmotionKind.Distress], precision: 4);
    }

    [Fact]
    public void Run_ContinueWithSameTable_IsNoOp()
    {
        // Глобальная семантика (вариант А): и без загрузки повторное «Продолжить»
        // с той же таблицей ничего не применяет.
        var session = CreateStand();
        var events = new[] { DistressEvent(0f), JoyEvent(2f) };
        var run = session.RunScenario(events, reset: true);
        Assert.True(run.Success);
        string afterRun = CaptureJson(session);

        var continued = session.RunScenario(events, reset: false);

        Assert.True(continued.Success);
        Assert.Equal(2, continued.SkippedCount);
        Assert.Equal(afterRun, CaptureJson(session));
        Assert.Equal(2, session.ReplayEventCount); // копии не дублируются
    }

    [Fact]
    public void Run_ContinueWithAppendedRow_AppliesOnlyNew()
    {
        var session = CreateStand();
        session.RunScenario(new[] { DistressEvent(0f) }, reset: true);

        var continued = session.RunScenario(new[] { DistressEvent(0f), JoyEvent(2f) }, reset: false);

        Assert.True(continued.Success);
        Assert.Equal(1, continued.SkippedCount);
        Assert.Equal(2, session.ReplayEventCount);
        Assert.Equal(0.9f, session.Engine.GetState(1).Emotions[EmotionKind.Joy], precision: 4);
    }

    [Fact]
    public void Continue_WithInvalidRowInSkippedPrefix_ValidationStillFails()
    {
        // Валидация идёт по ВСЕМ строкам, включая пропускаемые: невалидная строка в
        // префиксе не проходит молча (§5 задания).
        var session = CreateStand();
        session.RunScenario(new[] { DistressEvent(0f) }, reset: true);

        var result = session.RunScenario(new[]
        {
            new EventRow
            {
                PerceiverId = 1,
                AgentId = GameEvent.NoAgent,
                ActionId = 1,
                PatientId = 99, // несуществующий — строка формально в «префиксе» по позиции
                Status = EventStatus.Occurred,
                Time = 0f,
            },
        }, reset: false);

        Assert.False(result.Success);
        Assert.Contains("Строка 1", result.Error);
        Assert.Contains("PatientId = 99", result.Error);
    }

    private sealed class TempFile : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), System.IO.Path.GetRandomFileName() + ".json");

        public void Dispose()
        {
            try { if (System.IO.File.Exists(Path)) System.IO.File.Delete(Path); } catch { /* игнор */ }
        }
    }
}
