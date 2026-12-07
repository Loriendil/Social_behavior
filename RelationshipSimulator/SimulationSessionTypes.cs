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

/// <summary>
/// Объективное членство как исходная конфигурация сценария (UI-контракты S1/S2,
/// ADR-020 решение 4): прямое ребро `subject --MemberRelationship--> group`, хранящееся
/// у самого субъекта. Это НЕ `MembershipBelief` (субъективное убеждение живёт отдельным
/// путём `KnowMembership`/`SeedKnowledge` и фильтрацией Reset, ADR-020 решение 9) и НЕ
/// замена `InitialRelationConfig` (прямое отношение между NPC).
/// </summary>
public sealed record ObjectiveMembershipConfig(int SubjectId, int GroupId);

/// <summary>
/// Косвенное отношение как исходная конфигурация сценария (UI-контракты S1/S2,
/// ADR-020): ребро `from --SocialRelation--> to`, хранящееся у ВЛАДЕЛЬЦА `owner`
/// (представление владельца об отношении двух других узлов, возможно ошибочное);
/// обязательно `owner != from`. Не создаёт прямого отношения `from → to`.
/// Значения проходят конструктор `SocialRelation` (кламп конечных, отказ NaN/±∞).
/// </summary>
public sealed record IndirectRelationConfig(
    int OwnerId,
    int FromId,
    int ToId,
    float Liking,
    float Dominance,
    float Familiarity,
    float Solidarity);

/// <summary>Один семпл эмоций NPC в момент времени (для графика во времени).</summary>
public sealed record EmotionSample(int NpcId, float Time, EmotionVector Emotions);

/// <summary>
/// Структурированная диагностика одного фактически применённого шага `StepKind.Event`
/// (UI-контракты S1/S2): снимается из того же единственного вызова `Perceive` рабочего
/// прогона — без повторных `Perceive`, обращений к источнику желательности/ожиданий и
/// пересчёта модели. `SourceIndex` — нулевой индекс строки в ИСХОДНОМ списке
/// `IReadOnlyList<EventRow>`, переданном в конкретный `RunScenario`, до сортировки по
/// времени и до пропуска префикса «Продолжить» (не stepNumber и не порядковый номер
/// записи). `Potential` — негейтованный потенциал после модуляции личностью и
/// `AddCompounds` (тот же, что получают текстовые gate/zero-appraisal диагностики);
/// `EmotionsAfter` — состояние воспринимающего сразу после того же шага;
/// `RoleTrace` — фактическая трассировка ролевой модуляции того же вызова.
/// </summary>
public sealed record EventRunDiagnostics(
    int SourceIndex,
    int PerceiverId,
    int AgentId,
    int ActionId,
    int PatientId,
    float Time,
    EmotionVector Potential,
    EmotionVector EmotionsAfter,
    RoleModulationTrace RoleTrace);

/// <summary>
/// Результат RunScenario: текстовая сводка + признак сброса перед прогоном; Error — при исключении.
/// Diagnostics (R6-B1) — пояснения к шагам прогона: нулевые attitude/praise воспринимающего
/// (почему эмоции нулевые) и подпороговые потенциалы гейта возникновения (ADR-013, п. 8);
/// пустой список, если диагностировать нечего.
/// EventDiagnostics (UI-контракты S1/S2) — структурированные записи фактически
/// применённых шагов `StepKind.Event` того же прогона; публикуются только при полном
/// успехе, при ошибке — пустой список (частичные записи не публикуются).
/// </summary>
public sealed record RunResult(string Summary, bool ResetBeforeRun, string? Error, IReadOnlyList<string>? Diagnostics = null, int SkippedCount = 0, IReadOnlyList<EventRunDiagnostics>? EventDiagnostics = null)
{
    public bool Success => Error is null;

    /// <summary>Диагностика нулевых эмоций; никогда не null (пустой список по умолчанию).</summary>
    public IReadOnlyList<string> Diagnostics { get; } =
        Diagnostics ?? (IReadOnlyList<string>)Array.Empty<string>();

    /// <summary>Пошаговая диагностика применённых событий; никогда не null (пустой список при ошибке/отсутствии).</summary>
    public IReadOnlyList<EventRunDiagnostics> EventDiagnostics { get; } =
        EventDiagnostics ?? (IReadOnlyList<EventRunDiagnostics>)Array.Empty<EventRunDiagnostics>();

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
