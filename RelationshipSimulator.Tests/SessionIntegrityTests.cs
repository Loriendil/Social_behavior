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
