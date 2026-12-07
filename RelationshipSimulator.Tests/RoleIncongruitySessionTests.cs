using System.IO;
using RelationshipCore.Dynamics;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;
using RelationshipSimulator;

namespace RelationshipSimulator.Tests;

/// <summary>
/// Слой сессии подэтапа S2 (TASK_GLM_role_incongruity_s2.md §8.2–8.3): диагностика
/// ролевой модуляции в RunResult (одна строка только при применённой модуляции,
/// без повторных вызовов источника), жизненный цикл ролей/ожиданий как конфигурационных
/// данных (Reset/Replay не воскрешают удалённое и не дублируют), обрыв префикса
/// «Продолжить» при смене/очистке ActiveAgentRole в обеих перегрузках SameStep и
/// проброс CustomRoleExpectationSource во все движки сессии.
/// </summary>
public class RoleIncongruitySessionTests
{
    private const int Perceiver = 1, Agent = 2;
    private const int StealAction = 10;

    /// <summary>
    /// Сессия: два NPC, praise действия 10 у перцепиента (−0.6), роль «police» у агента
    /// и норма police/steal = −0.8 — все как конфигурационные данные (переживают Reset).
    /// Действие 10 НЕ заведено в ActionDictionary — чисто атрибутивное (R2).
    /// </summary>
    private static SimulationSession CreateConfiguredSession()
    {
        var session = new SimulationSession();
        ResetWithRoles(session);
        return session;
    }

    private static void ResetWithRoles(SimulationSession session) =>
        session.ResetPreservingConfig(
            new[] { new NpcConfig(Perceiver, 0f, 0f), new NpcConfig(Agent, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            new[] { new PraiseConfig(Perceiver, StealAction, -0.6f) },
            Array.Empty<InitialRelationConfig>(),
            npcRoles: new[] { new NpcRoleConfig(Agent, "police") },
            roleExpectations: new[] { new RoleExpectationConfig("police", StealAction, -0.8f) });

    private static EventRow StealEvent(float time = 0f, string? role = null) => new()
    {
        Kind = StepKind.Event,
        PerceiverId = Perceiver,
        AgentId = Agent,
        ActionId = StealAction,
        PatientId = Perceiver,
        Status = EventStatus.Occurred,
        Certainty = 1f,
        Time = time,
        ActiveAgentRole = role,
    };

    private static string? RoleModulationLine(RunResult result) =>
        result.Diagnostics?.FirstOrDefault(d => d.Contains("ролевая модуляция"));

    // ===================== §8.2: диагностика =====================

    [Fact]
    public void RunResult_ActiveEventWithExpectation_SingleRoleModulationLine()
    {
        var session = CreateConfiguredSession();

        var result = session.RunScenario(new[] { StealEvent() }, reset: true);

        Assert.True(result.Success);
        var line = RoleModulationLine(result);
        Assert.NotNull(line);
        // Одна строка на шаг — фактические selectedRole/origin/e/p/p_mod.
        Assert.Single(result.Diagnostics!, d => d.Contains("ролевая модуляция"));
        Assert.Contains("роль \"police\"", line);
        Assert.Contains("origin=A2", line);
        Assert.Contains("e=-0.80", line);
        Assert.Contains("p=0.60", line);
        Assert.Contains("p_mod=0.76", line);
        // Двусторонняя модуляция реально применена: Reproach = 0.76, а не 0.6.
        Assert.Equal(0.76f, session.Engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    [Fact]
    public void RunResult_ZeroExpectation_NoRoleModulationLine()
    {
        // Роль есть, нормы нет: e = 0 → строки нет, результат побитово S1 (Reproach = 0.6).
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(Perceiver, 0f, 0f), new NpcConfig(Agent, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            new[] { new PraiseConfig(Perceiver, StealAction, -0.6f) },
            Array.Empty<InitialRelationConfig>(),
            npcRoles: new[] { new NpcRoleConfig(Agent, "police") });

        var result = session.RunScenario(new[] { StealEvent() }, reset: true);

        Assert.True(result.Success);
        Assert.Null(RoleModulationLine(result));
        Assert.Equal(0.6f, session.Engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    [Fact]
    public void RunResult_DisconfirmedWithExpectation_NoRoleModulationLine()
    {
        // e != 0 и praise != 0, но Disconfirmed: ветвь атрибуции не активна —
        // IsApplied = false, строки нет, Reproach не возникает.
        var session = CreateConfiguredSession();
        var row = StealEvent();
        row.Status = EventStatus.Disconfirmed;
        row.Certainty = 0f;

        var result = session.RunScenario(new[] { row }, reset: true);

        Assert.True(result.Success);
        Assert.Null(RoleModulationLine(result));
        Assert.Equal(0f, session.Engine.GetState(Perceiver).Emotions[EmotionKind.Reproach]);
    }

    [Fact]
    public void RunResult_NoAgent_NoRoleModulationLine()
    {
        var session = CreateConfiguredSession();
        var row = StealEvent();
        row.AgentId = GameEvent.NoAgent;

        var result = session.RunScenario(new[] { row }, reset: true);

        Assert.True(result.Success);
        Assert.Null(RoleModulationLine(result));
    }

    private sealed class CountingRoleSource : IRoleExpectationSource
    {
        public int Calls { get; private set; }

        public float GetExpectedness(int perceiverId, string role, ActionId action)
        {
            Calls++;
            return role == "father" ? -0.9f : -0.8f;
        }
    }

    [Fact]
    public void RunResult_DiagnosticsAddNoExtraSourceCalls_A2ShowsWinner()
    {
        // Внешний источник со счётчиком: A2 по двум ролям агента — ровно 2 вызова за
        // проход вычисления события; формирование диагностики НЕ добавляет вызовов;
        // строка показывает именно победившую роль (father: |−0.9| > |−0.8|).
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(Perceiver, 0f, 0f), new NpcConfig(Agent, 0f, 0f) },
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            new[] { new PraiseConfig(Perceiver, StealAction, -0.6f) },
            Array.Empty<InitialRelationConfig>(),
            npcRoles: new[] { new NpcRoleConfig(Agent, "police"), new NpcRoleConfig(Agent, "father") });
        var source = new CountingRoleSource();
        session.CustomRoleExpectationSource = source;

        var result = session.RunScenario(new[] { StealEvent() }, reset: true);

        Assert.True(result.Success);
        Assert.Equal(2, source.Calls);
        var line = RoleModulationLine(result);
        Assert.NotNull(line);
        Assert.Contains("роль \"father\"", line);
        // Диагностика прочитана из трассировки того же прохода — счётчик не вырос.
        _ = result.Diagnostics!.Count;
        Assert.Equal(2, source.Calls);
        Assert.Equal(0.78f, session.Engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    [Fact]
    public void RunResult_ExplicitRoleLine_OriginExplicit()
    {
        var session = CreateConfiguredSession();

        var result = session.RunScenario(new[] { StealEvent(role: "police") }, reset: true);

        Assert.True(result.Success);
        var line = RoleModulationLine(result);
        Assert.NotNull(line);
        Assert.Contains("origin=Explicit", line);
        Assert.Contains("роль \"police\"", line);
    }

    // ===================== §8.3: жизненный цикл =====================

    [Fact]
    public void RemovedRole_NotResurrectedByResetRun_RepeatedReset_OrReplay()
    {
        var session = CreateConfiguredSession();
        Assert.True(session.RemoveNpcRole(Agent, "police"));

        Assert.True(session.RunScenario(new[] { StealEvent() }, reset: true).Success);
        Assert.False(session.Engine.GetState(Agent).HasRole("police"));
        Assert.Equal(0.6f, session.Engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);

        // Повторный reset без конфигурационных изменений — та же картина.
        Assert.True(session.RunScenario(Array.Empty<EventRow>(), reset: true).Success);
        Assert.False(session.Engine.GetState(Agent).HasRole("police"));

        // Replay из конфигурации: роли не воскрешаются и там. Reset-прогон с пустой
        // таблицей очистил накопленные события — восстановим их повторным прогоном.
        Assert.True(session.RunScenario(new[] { StealEvent() }, reset: true).Success);
        var grid = session.SampleEmotions(2);
        var atZero = grid.Single(s => s.NpcId == Perceiver && s.Time == 0f);
        Assert.Equal(0.6f, atZero.Emotions[EmotionKind.Reproach], precision: 5);
    }

    [Fact]
    public void RemovedExpectation_NotResurrectedByResetRun()
    {
        var session = CreateConfiguredSession();
        Assert.True(session.RemoveRoleExpectedness("police", StealAction));

        Assert.True(session.RunScenario(new[] { StealEvent() }, reset: true).Success);

        Assert.Equal(0f, session.Engine.RoleExpectations.GetExpectedness("police", new ActionId(StealAction)));
        Assert.Equal(0.6f, session.Engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    [Fact]
    public void RepeatedReset_DoesNotDuplicateRolesAndExpectations()
    {
        var session = CreateConfiguredSession();

        Assert.True(session.RunScenario(new[] { StealEvent() }, reset: true).Success);
        Assert.True(session.RunScenario(new[] { StealEvent() }, reset: true).Success);

        Assert.Equal(new[] { "police" }, session.Engine.GetState(Agent).ToRolesSnapshot());
        Assert.Single(session.Engine.RoleExpectations.ToSnapshot());
    }

    [Fact]
    public void RemoveNpc_CleansRoles_ResetDoesNotResurrect()
    {
        var session = CreateConfiguredSession();
        Assert.True(session.RemoveNpc(Agent));

        Assert.True(session.RunScenario(new[] { StealEvent(0f, agentId: Perceiver) }, reset: true).Success);

        Assert.False(session.Engine.TryGetState(Agent, out _));
        Assert.True(session.Engine.TryGetState(Perceiver, out _));
    }

    private static EventRow StealEvent(float time, int agentId) => new()
    {
        Kind = StepKind.Event,
        PerceiverId = Perceiver,
        AgentId = agentId,
        ActionId = StealAction,
        PatientId = Perceiver,
        Status = EventStatus.Occurred,
        Certainty = 1f,
        Time = time,
    };

    [Fact]
    public void RemoveAction_CleansExpectations_EvenWithoutActionDictionaryEntry()
    {
        // Действие 10 — чисто атрибутивное: записи в ActionDictionary нет, RemoveAction
        // возвращает false, но ролевые ожидания действия обязаны уйти из движка и конфига.
        var session = CreateConfiguredSession();
        Assert.Equal(0f, session.Actions.GetEffect(new ActionId(StealAction)));

        Assert.False(session.RemoveAction(StealAction));
        Assert.Equal(0f, session.Engine.RoleExpectations.GetExpectedness("police", new ActionId(StealAction)));

        Assert.True(session.RunScenario(new[] { StealEvent(0f, Agent) }, reset: true).Success);
        Assert.Equal(0f, session.Engine.RoleExpectations.GetExpectedness("police", new ActionId(StealAction)));
        Assert.Equal(0.6f, session.Engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);
    }

    // ===================== SameStep: префикс «Продолжить» =====================

    [Fact]
    public void SameStep_ActiveAgentRoleChange_OrClear_BreaksPrefix_RowRow()
    {
        // Перегрузка SameStep(EventRow, EventRow): повторный прогон без reset
        // пропускает уже применённые строки; смена роли и очистка «строка → null»
        // обрывают префикс (нормализация Trim + OrdinalIgnoreCase).
        var session = CreateConfiguredSession();
        var first = StealEvent();
        first.ActiveAgentRole = " police ";
        Assert.True(session.RunScenario(new[] { first }, reset: true).Success);

        // Та же роль в другом написании — префикс распознан, строка пропущена.
        var same = StealEvent();
        same.ActiveAgentRole = "POLICE";
        Assert.Equal(1, session.RunScenario(new[] { same }, reset: false).SkippedCount);

        // Другая роль — префикс оборван, строка применена повторно.
        var changed = StealEvent();
        changed.ActiveAgentRole = "father";
        Assert.Equal(0, session.RunScenario(new[] { changed }, reset: false).SkippedCount);

        // Очистка «строка → null» — тоже обрыв.
        var cleared = StealEvent();
        cleared.ActiveAgentRole = null;
        Assert.Equal(0, session.RunScenario(new[] { cleared }, reset: false).SkippedCount);
    }

    [Fact]
    public async Task SameStep_ActiveAgentRoleChange_OrClear_BreaksPrefix_RowSnapshot()
    {
        // Перегрузка SameStep(EventRow, EventSnapshot): события загруженного снапшота —
        // префикс сравнивается с baseline; смена/очистка роли обрывает и его.
        string path = Path.Combine(Path.GetTempPath(), $"s2-{Guid.NewGuid():N}.json");
        try
        {
            var session = CreateConfiguredSession();
            var saved = StealEvent();
            saved.ActiveAgentRole = "police";
            await session.SaveToAsync(path, new[] { saved });

            var loaded = new SimulationSession();
            ResetWithRoles(loaded);
            Assert.True((await loaded.LoadFromAsync(path)).Success);

            // Та же роль — префикс распознан.
            var same = StealEvent();
            same.ActiveAgentRole = "police";
            Assert.Equal(1, loaded.RunScenario(new[] { same }, reset: false).SkippedCount);

            // Другая роль — обрыв.
            var changed = StealEvent();
            changed.ActiveAgentRole = "father";
            Assert.Equal(0, loaded.RunScenario(new[] { changed }, reset: false).SkippedCount);

            // Очистка — обрыв.
            var cleared = StealEvent();
            cleared.ActiveAgentRole = null;
            Assert.Equal(0, loaded.RunScenario(new[] { cleared }, reset: false).SkippedCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ===================== Проброс CustomRoleExpectationSource =====================

    [Fact]
    public void CustomRoleExpectationSource_SurvivesRunScenario_Reset_SaveLoad_Replay()
    {
        var source = new CountingRoleSource();
        var session = new SimulationSession();
        ResetWithRoles(session);
        session.CustomRoleExpectationSource = source;
        // Источник возвращает father → −0.9, police → −0.8: A2 победит «father».
        session.AddNpcRole(Agent, "father");

        // RunScenario: рабочий (атомарный) движок прогоняет сценарий с внешним источником.
        Assert.True(session.RunScenario(new[] { StealEvent() }, reset: true).Success);
        Assert.Same(source, session.Engine.CustomRoleExpectationSource);
        Assert.Equal(2, source.Calls);
        Assert.Equal(0.78f, session.Engine.GetState(Perceiver).Emotions[EmotionKind.Reproach], precision: 5);

        // Reset: пересозданный движок получает внешний источник, а не старую таблицу.
        Assert.True(session.RunScenario(Array.Empty<EventRow>(), reset: true).Success);
        Assert.Same(source, session.Engine.CustomRoleExpectationSource);

        // Replay из конфигурации: движок сетки тоже использует внешний источник
        // (перед повторным прогоном восстановим накопленные события — reset их очистил).
        Assert.True(session.RunScenario(new[] { StealEvent() }, reset: true).Success);
        var grid = session.SampleEmotions(2);
        var atZero = grid.Single(s => s.NpcId == Perceiver && s.Time == 0f);
        Assert.Equal(0.78f, atZero.Emotions[EmotionKind.Reproach], precision: 5);
    }

    [Fact]
    public async Task CustomRoleExpectationSource_SurvivesSaveLoad()
    {
        var source = new CountingRoleSource();
        var session = CreateConfiguredSession();
        session.CustomRoleExpectationSource = source;
        Assert.True(session.RunScenario(new[] { StealEvent() }, reset: true).Success);
        int callsBeforeSave = source.Calls;

        string path = Path.Combine(Path.GetTempPath(), $"s2-load-{Guid.NewGuid():N}.json");
        try
        {
            await session.SaveToAsync(path, Array.Empty<EventRow>());
            var loaded = new SimulationSession();
            ResetWithRoles(loaded);
            loaded.CustomRoleExpectationSource = source;
            Assert.True((await loaded.LoadFromAsync(path)).Success);

            // Загруженный движок использует внешний источник (сервис, не данные).
            Assert.Same(source, loaded.Engine.CustomRoleExpectationSource);
            var row = StealEvent(1f);
            Assert.True(loaded.RunScenario(new[] { row }, reset: false).Success);
            Assert.Equal(callsBeforeSave + 1, source.Calls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void BuiltInTable_BelongsToCurrentEngine_NoStaleReferenceLeak()
    {
        // null-источник: движок использует СВОЮ таблицу; пересоздание движка создаёт
        // новую таблицу с содержимым из конфига — ссылки на таблицу выброшенного
        // движка не утекают в новый.
        var session = CreateConfiguredSession();
        var staleTable = session.Engine.RoleExpectations;
        Assert.Null(session.Engine.CustomRoleExpectationSource);
        Assert.Equal(-0.8f, staleTable.GetExpectedness("police", new ActionId(StealAction)), precision: 5);

        Assert.True(session.RunScenario(Array.Empty<EventRow>(), reset: true).Success);

        Assert.NotSame(staleTable, session.Engine.RoleExpectations);
        Assert.Null(session.Engine.CustomRoleExpectationSource);
        // Содержимое пересоздано из конфига — норма действует и в новом движке.
        Assert.Equal(-0.8f, session.Engine.RoleExpectations.GetExpectedness("police", new ActionId(StealAction)), precision: 5);
    }

    // ===================== Валидация сценария =====================

    [Fact]
    public void ValidateEvents_EmptyOrWhitespaceRole_RejectedWithLineNumber()
    {
        var session = CreateConfiguredSession();
        var row = StealEvent();
        row.ActiveAgentRole = "   ";

        var result = session.RunScenario(new[] { row }, reset: true);

        Assert.False(result.Success);
        Assert.Contains("Строка 1", result.Error);
        Assert.Contains("ActiveAgentRole", result.Error);
    }

    [Fact]
    public void ValidateEvents_RoleOnNonEventStep_Rejected()
    {
        var session = CreateConfiguredSession();
        var row = StealEvent();
        row.Kind = StepKind.Observation;
        row.PatientId = Agent;
        row.ActiveAgentRole = "police";

        var result = session.RunScenario(new[] { row }, reset: true);

        Assert.False(result.Success);
        Assert.Contains("только у шага Event", result.Error);
    }

    // ===================== Роли через сессию: API-контракт =====================

    [Fact]
    public void AddNpcRole_UnknownNpc_Throws_RoleApiValidated()
    {
        var session = CreateConfiguredSession();

        Assert.Throws<InvalidOperationException>(() => session.AddNpcRole(999, "police"));
        Assert.Throws<ArgumentException>(() => session.AddNpcRole(Agent, "   "));
        Assert.Throws<ArgumentNullException>(() => session.AddNpcRole(Agent, null!));

        // Идемпотентность: повтор в другом регистре — no-op, не дубль в конфиге.
        session.AddNpcRole(Agent, "POLICE");
        Assert.Equal(new[] { "police" }, session.Engine.GetState(Agent).ToRolesSnapshot());

        Assert.True(session.RemoveNpcRole(Agent, "  police  "));
        Assert.False(session.RemoveNpcRole(Agent, "police"));
    }

    [Fact]
    public void SetRoleExpectedness_ValidatesAndClampsThroughCore()
    {
        var session = CreateConfiguredSession();

        Assert.Throws<ArgumentException>(() => session.SetRoleExpectedness("  ", 1, 0.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.SetRoleExpectedness("police", 1, float.NaN));

        // Конечное вне [-1,1] клампится ядром; конфиг хранит клампнутое значение.
        session.SetRoleExpectedness("police", 11, 2f);
        Assert.Equal(1f, session.Engine.RoleExpectations.GetExpectedness("police", new ActionId(11)), precision: 5);

        // Клампнутое ожидание переживает reset (конфиг синхронизирован).
        Assert.True(session.RunScenario(Array.Empty<EventRow>(), reset: true).Success);
        Assert.Equal(1f, session.Engine.RoleExpectations.GetExpectedness("police", new ActionId(11)), precision: 5);
    }
}
