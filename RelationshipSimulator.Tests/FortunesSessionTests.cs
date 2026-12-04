using System.IO;
using RelationshipCore.Dynamics;
using RelationshipCore.Persistence;
using RelationshipSimulator;

namespace RelationshipSimulator.Tests;

/// <summary>
/// Слой сессии этапа C (TASK_GLM_stageC_fortunes_rev1.md §6.7, §7.3, §8.2): жизненный цикл
/// пользовательского IDesirabilitySource (RunScenario/Reset/Save-Load/Replay), merits в
/// конфиге, контекстные переопределения EventRow в прогоне и «Продолжить», валидация.
/// </summary>
public class FortunesSessionTests
{
    private static readonly EventRow[] HappyRow =
    {
        new()
        {
            Kind = StepKind.Event,
            PerceiverId = 1,
            AgentId = 2,
            ActionId = 1,
            PatientId = 2,
            Status = EventStatus.Occurred,
            Time = 0f,
        },
    };

    [Fact]
    public void DesirabilitySource_DefaultIsEngineSingleton()
    {
        var session = new SimulationSession();
        Assert.Equal(EngineDesirabilitySource.Default, session.DesirabilitySource);
        Assert.Equal(EngineDesirabilitySource.Default, session.Engine.DesirabilitySource);
    }

    [Fact]
    public void DesirabilitySource_Null_Rejected()
    {
        var session = new SimulationSession();
        Assert.Throws<ArgumentNullException>(() => session.DesirabilitySource = null!);
    }

    [Fact]
    public async Task DesirabilitySource_SurvivesRunScenarioResetSaveLoadAndReplay()
    {
        // Обязательный интеграционный тест (§6.7): пользовательский источник даёт особый
        // результат ДО и ПОСЛЕ RunScenario (атомарная копия), Reset, Save/Load и Replay
        // (из конфига и из снапшота baseline).
        var session = CreateConfiguredSession();
        var custom = new ConstantDesirabilitySource(0.9f);
        session.DesirabilitySource = custom;

        // 1. Прямой Perceive на текущем движке: Well-being из заглушки, Fortunes нет.
        session.Engine.Perceive(1, GameEvent.Occurred(2, new ActionId(1), 2), 0f);
        var state = session.Engine.GetState(1);
        Assert.Equal(0.9f, state.Emotions[EmotionKind.Joy], precision: 5);
        Assert.Equal(0f, state.Emotions[EmotionKind.HappyFor]);

        // 2. Атомарный RunScenario: рабочий движок наследует источник; коммит сохраняет его.
        var first = session.RunScenario(HappyRow, reset: false);
        Assert.True(first.Success);
        Assert.Equal(0.9f, session.Engine.GetState(1).Emotions[EmotionKind.Joy], precision: 5);
        Assert.Same(custom, session.Engine.DesirabilitySource);

        // 3. Replay из конфигурации таблиц: движок baseline получает источник.
        var grid = session.SampleEmotions(2);
        var atZero = grid.Single(s => s.NpcId == 1 && s.Time == 0f);
        Assert.Equal(0.9f, atZero.Emotions[EmotionKind.Joy], precision: 5);

        // 4. Reset: пересозданный движок получает источник.
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, 0.8f) },
            new[] { new AttitudeConfig(1, 2, 0.6f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
        Assert.Same(custom, session.Engine.DesirabilitySource);

        // 5. Save/Load: файл источника не содержит; восстановленный движок получает текущий.
        // Replay поверх загруженного baseline идёт движком с тем же источником.
        await SaveLoadAndReplayWithCustomSource(session, HappyRow, custom);
    }

    private static async Task SaveLoadAndReplayWithCustomSource(
        SimulationSession session, EventRow[] events, ConstantDesirabilitySource custom)
    {
        string path = Path.Combine(Path.GetTempPath(), $"fortunes-{Guid.NewGuid():N}.json");
        try
        {
            await session.SaveToAsync(path, events);

            var loaded = new SimulationSession();
            loaded.DesirabilitySource = custom;
            var loadResult = await loaded.LoadFromAsync(path);
            Assert.True(loadResult.Success);
            Assert.Same(custom, loaded.Engine.DesirabilitySource);

            // События после загрузки: реплей поверх снапшота-baseline движком с источником.
            var newRow = new EventRow
            {
                Kind = StepKind.Event,
                PerceiverId = 1,
                AgentId = 2,
                ActionId = 1,
                PatientId = 2,
                Status = EventStatus.Occurred,
                Time = 1f,
            };
            var run = loaded.RunScenario(new[] { newRow }, reset: false);
            Assert.True(run.Success);
            Assert.Equal(0.9f, loaded.Engine.GetState(1).Emotions[EmotionKind.Joy], precision: 5);

            var grid = loaded.SampleEmotions(2);
            var atOne = grid.Single(s => s.NpcId == 1 && s.Time == 1f);
            Assert.Equal(0.9f, atOne.Emotions[EmotionKind.Joy], precision: 5);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ResetPreservingConfig_AppliesAndKeepsMeritsThroughReset()
    {
        // Merits — часть конфига: reset-прогоны их не теряют; удаление NPC вычищает
        // связанные записи из конфига (не воскрешаются).
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            merits: new[] { new MeritConfig(1, 2, 0.7f) });

        Assert.Equal(0.7f, session.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5);

        var result = session.RunScenario(Array.Empty<EventRow>(), reset: true);
        Assert.True(result.Success);
        Assert.Equal(0.7f, session.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5);

        // Удаление NPC 2 вычищает его merits из конфига: reset не воскрешает.
        Assert.True(session.RemoveNpc(2));
        var afterRemoval = session.RunScenario(Array.Empty<EventRow>(), reset: true);
        Assert.True(afterRemoval.Success);
        Assert.Equal(0f, session.Engine.GetState(1).Appraisal.GetMerit(2));
    }

    [Fact]
    public async Task RunScenario_EventRowOverrides_FlowIntoEngineAndSnapshot()
    {
        // EventRow переносит оба override в Perceive; Save/Load возвращает их в Events;
        // числа сверены: HappyFor = √(0.6·0.8) × (1 − 0.75·0.6) = 0.381051 (ослаблен
        // конфликтом «друг, но незаслуженно»), Resentment = √(0.6·0.8) = 0.692820.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f), new NpcConfig(3, 0f, 0f) },
            new[] { new ActionConfig(1, 0.7f) },
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            new[] { new InitialRelationConfig(1, 2, 0.6f, 0f, 0f, 0f) });

        var row = new EventRow
        {
            Kind = StepKind.Event,
            PerceiverId = 1,
            AgentId = 3,
            ActionId = 1,
            PatientId = 2,
            Status = EventStatus.Occurred,
            Time = 0f,
            Deservingness = -0.6f,
            PresumedDesirabilityForOther = 0.8f,
        };
        var run = session.RunScenario(new[] { row }, reset: false);

        Assert.True(run.Success);
        var state = session.Engine.GetState(1);
        Assert.Equal(0.381051f, state.Emotions[EmotionKind.HappyFor], precision: 5);
        Assert.Equal(0.692820f, state.Emotions[EmotionKind.Resentment], precision: 5);

        // Save/Load: override-поля шага переживают round-trip через сессию.
        await SaveRowAndCheckOverrides(session, row);
    }

    private static async Task SaveRowAndCheckOverrides(SimulationSession session, EventRow row)
    {
        string path = Path.Combine(Path.GetTempPath(), $"fortunes-row-{Guid.NewGuid():N}.json");
        try
        {
            await session.SaveToAsync(path, new[] { row });
            var loaded = new SimulationSession();
            var loadResult = await loaded.LoadFromAsync(path);
            Assert.True(loadResult.Success);
            var step = Assert.Single(loadResult.Events!);
            Assert.Equal(-0.6f, step.Deservingness);
            Assert.Equal(0.8f, step.PresumedDesirabilityForOther);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Continue_OverrideChange_BreaksRecognizedPrefix()
    {
        // SameStep сравнивает новые поля: изменение override обрывает префикс «Продолжить»,
        // и шаг применяется заново; повторный Continue без изменений шаг не дублирует.
        // Важна передача РАЗНЫХ экземпляров строк: _lastEvents хранит применённые объекты,
        // и мутация той же инстанции исказила бы и накопленную историю.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());

        EventRow Row(float deservingness) => new()
        {
            Kind = StepKind.Event,
            PerceiverId = 1,
            AgentId = 2,
            ActionId = 1,
            PatientId = 1,
            Status = EventStatus.Occurred,
            Time = 0f,
            Deservingness = deservingness,
        };

        var first = session.RunScenario(new[] { Row(0.3f) }, reset: false);
        Assert.True(first.Success);
        Assert.Equal(0, first.SkippedCount);

        // Тот же шаг — префикс распознан, применения нет.
        var second = session.RunScenario(new[] { Row(0.3f) }, reset: false);
        Assert.True(second.Success);
        Assert.Equal(1, second.SkippedCount);

        // Изменение override обрывает префикс — шаг применяется заново.
        var third = session.RunScenario(new[] { Row(-0.3f) }, reset: false);
        Assert.True(third.Success);
        Assert.Equal(0, third.SkippedCount);

        // Новый накопленный префикс (обе строки истории) снова распознаётся целиком.
        var fourth = session.RunScenario(new[] { Row(0.3f), Row(-0.3f) }, reset: false);
        Assert.True(fourth.Success);
        Assert.Equal(2, fourth.SkippedCount);
    }

    [Fact]
    public void RunScenario_OverridesAtNonEventStep_RejectedByValidation()
    {
        var session = new SimulationSession();
        session.AddNpc(); // 1
        session.AddNpc(); // 2

        var row = new EventRow
        {
            Kind = StepKind.Observation,
            PerceiverId = 1,
            PatientId = 2,
            Time = 0f,
            Deservingness = 0.5f,
        };
        var result = session.RunScenario(new[] { row }, reset: false);

        Assert.False(result.Success);
        Assert.Contains("только у шага Event", result.Error);
    }

    [Fact]
    public void RunScenario_OverrideRangeViolations_RejectedByValidation()
    {
        var session = new SimulationSession();
        session.AddNpc(); // 1
        session.AddNpc(); // 2

        var outOfRange = new EventRow
        {
            Kind = StepKind.Event,
            PerceiverId = 1,
            AgentId = 2,
            ActionId = 1,
            PatientId = 2,
            Status = EventStatus.Occurred,
            Time = 0f,
            Deservingness = 1.5f,
        };
        var rangeResult = session.RunScenario(new[] { outOfRange }, reset: false);
        Assert.False(rangeResult.Success);
        Assert.Contains("Deservingness", rangeResult.Error);

        var nonFinite = new EventRow
        {
            Kind = StepKind.Event,
            PerceiverId = 1,
            AgentId = 2,
            ActionId = 1,
            PatientId = 2,
            Status = EventStatus.Occurred,
            Time = 0f,
            PresumedDesirabilityForOther = float.NaN,
        };
        var nanResult = session.RunScenario(new[] { nonFinite }, reset: false);
        Assert.False(nanResult.Success);
        Assert.Contains("PresumedDesirabilityForOther", nanResult.Error);
    }

    [Fact]
    public void Diagnostics_StrangerDeservingness_NoFalseZeroWarning()
    {
        var session = CreateZeroAppraisalSession();
        var row = FreshHappyRow();
        row.Deservingness = -0.7f;
        row.PresumedDesirabilityForOther = -0.8f;

        var result = session.RunScenario(new[] { row }, reset: false);

        Assert.True(result.Success);
        Assert.Equal(0.748331f, session.Engine.GetState(1).Emotions[EmotionKind.SorryFor], precision: 5);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.DoesNotContain("не отреагировал", diagnostic);
        Assert.Contains("Deservingness/Merit", diagnostic);
    }

    [Fact]
    public void Diagnostics_BackgroundMerit_NoFalseZeroWarning()
    {
        var session = CreateZeroAppraisalSession();
        session.Engine.GetState(1).Appraisal.SetMerit(2, 0.7f);
        var row = FreshHappyRow();
        row.PresumedDesirabilityForOther = -0.8f;

        var result = session.RunScenario(new[] { row }, reset: false);

        Assert.True(result.Success);
        Assert.Equal(0.748331f, session.Engine.GetState(1).Emotions[EmotionKind.SorryFor], precision: 5);
        Assert.DoesNotContain(result.Diagnostics, d => d.Contains("не отреагировал"));
    }

    [Fact]
    public void Diagnostics_CustomDesirabilitySource_NoFalseZeroWarning()
    {
        var session = CreateZeroAppraisalSession();
        session.DesirabilitySource = new ConstantDesirabilitySource(0.9f);

        var result = session.RunScenario(HappyRow, reset: false);

        Assert.True(result.Success);
        Assert.Equal(0.9f, session.Engine.GetState(1).Emotions[EmotionKind.Joy], precision: 5);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.DoesNotContain("не отреагировал", diagnostic);
        Assert.Contains("IDesirabilitySource", diagnostic);
    }

    [Fact]
    public void Diagnostics_ExplicitNeutralOther_ExplainsZeroWithoutFalseHope()
    {
        var session = CreateConfiguredSession();
        var row = FreshHappyRow();
        row.PresumedDesirabilityForOther = 0f;

        var result = session.RunScenario(new[] { row }, reset: false);

        Assert.True(result.Success);
        Assert.Equal(0f, session.Engine.GetState(1).Emotions[EmotionKind.HappyFor]);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Contains("нейтральн", diagnostic);
        Assert.Contains("Fortunes-of-others", diagnostic);
        Assert.Contains("Well-being", diagnostic);
        Assert.DoesNotContain("эмоция ещё может возникнуть по ветке желательности", diagnostic);
    }

    private static EventRow FreshHappyRow() => new()
    {
        Kind = StepKind.Event,
        PerceiverId = 1,
        AgentId = 2,
        ActionId = 1,
        PatientId = 2,
        Status = EventStatus.Occurred,
        Time = 0f,
    };

    private static SimulationSession CreateZeroAppraisalSession()
    {
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, 0.8f) },
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
        return session;
    }

    private static SimulationSession CreateConfiguredSession()
    {
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, 0.8f) },
            new[] { new AttitudeConfig(1, 2, 0.6f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
        return session;
    }

    /// <summary>Источник-заглушка с постоянным Well-being — «особый результат».</summary>
    private sealed class ConstantDesirabilitySource(float wellBeingPositive) : IDesirabilitySource
    {
        public DesirabilityAssessment Evaluate(in DesirabilityContext context) =>
            new(wellBeingPositive, 0f, 0f, 0f, 0f, hasFortunesOfOthers: false);
    }
}
