using RelationshipCore.Dynamics;
using RelationshipCore.Persistence;

namespace RelationshipSimulator;

// DTO-типы для SimulationSession (E5-W1): конфигурация таблиц (передаётся в ResetPreservingConfig),
// результаты операций (RunScenario, LoadFrom) и семплы эмоций для графика. Все типы — простые
// данные без зависимости от System.Windows: Session тестируется как обычный unit-класс.

/// <summary>Конфигурация одного NPC для ResetPreservingConfig: личность.</summary>
public sealed record NpcConfig(int EntityId, float Extraversion, float Neuroticism);

/// <summary>Конфигурация одного действия: объективный эффект.</summary>
public sealed record ActionConfig(int ActionId, float Effect);

/// <summary>Субъективная установка NPC (OwnerId) к сущности (TargetEntityId).</summary>
public sealed record AttitudeConfig(int OwnerId, int TargetEntityId, float Value);

/// <summary>Субъективная моральная оценка NPC (OwnerId) действия (ActionId).</summary>
public sealed record PraiseConfig(int OwnerId, int ActionId, float Value);

/// <summary>
/// Фоновая заслуженность NPC (OwnerId) сущности (TargetEntityId) ∈ [-1,1] — этап C:
/// Deservingness события без контекстного переопределения выводится как
/// Sign(d_other) × Merit(patient).
/// </summary>
public sealed record MeritConfig(int OwnerId, int TargetEntityId, float Value);

/// <summary>Начальное отношение FromId → ToId между NPC (SocialRelation).</summary>
public sealed record InitialRelationConfig(int FromId, int ToId, float Liking, float Dominance, float Familiarity, float Solidarity);

/// <summary>
/// Социальная роль NPC (подэтап S2, ADR-021): конфигурационные данные сценария —
/// переживают Reset/Replay через конфиг сессии. Роль нормализуется Trim'ом у ядра
/// (NpcState.AddRole), сравнение регистронезависимое.
/// </summary>
public sealed record NpcRoleConfig(int NpcId, string Role);

/// <summary>
/// Ролевое ожидание (подэтап S2, ADR-021): ожидаемость действия ∈ [-1,1] для носителя
/// роли — разделяемая социальная норма [П]. Конфигурационные данные сценария: норма
/// валидируется и клампится ядром (RoleExpectationTable.SetExpectedness).
/// </summary>
public sealed record RoleExpectationConfig(string Role, int ActionId, float Expectedness);

/// <summary>Один семпл эмоций NPC в момент времени (для графика во времени).</summary>
public sealed record EmotionSample(int NpcId, float Time, EmotionVector Emotions);

/// <summary>
/// Результат RunScenario: текстовая сводка + признак сброса перед прогоном; Error — при исключении.
/// Diagnostics (R6-B1) — пояснения к шагам прогона: нулевые attitude/praise воспринимающего
/// (почему эмоции нулевые) и подпороговые потенциалы гейта возникновения (ADR-013, п. 8);
/// пустой список, если диагностировать нечего.
/// </summary>
public sealed record RunResult(string Summary, bool ResetBeforeRun, string? Error, IReadOnlyList<string>? Diagnostics = null, int SkippedCount = 0)
{
    public bool Success => Error is null;

    /// <summary>Диагностика нулевых эмоций; никогда не null (пустой список по умолчанию).</summary>
    public IReadOnlyList<string> Diagnostics { get; } =
        Diagnostics ?? (IReadOnlyList<string>)Array.Empty<string>();

    /// <summary>
    /// Сколько строк таблицы пропущено как уже применённые (идемпотентное «Продолжить»,
    /// TASK_continue_after_load_events_rev1.md). 0 при reset-прогоне (он применяет всю
    /// таблицу) и при ошибке.
    /// </summary>
    public int SkippedCount { get; } = SkippedCount;
}

/// <summary>
/// Результат LoadFrom: успех/ошибка; при успехе — восстановленный снапшот (для заполнения
/// UI-коллекций) и нормализованные события сценария (для legacy-файлов v2–v4 отличаются от
/// сырых: dc раскладывается в Status/Certainty — см. SnapshotMapper.Restore).
/// </summary>
public sealed record LoadResult(SimulationSnapshot? Snapshot, string? Error, IReadOnlyList<EventSnapshot>? Events = null)
{
    public bool Success => Error is null && Snapshot is not null;

    public static LoadResult Ok(SimulationSnapshot snapshot, IReadOnlyList<EventSnapshot> events) => new(snapshot, null, events);

    public static LoadResult Fail(string error) => new(null, error);
}
