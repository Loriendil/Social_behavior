using System.Text.Json.Serialization;
using RelationshipCore.Dynamics;

namespace RelationshipCore.Persistence;

/// <summary>
/// Полное состояние симуляции, пригодное для сериализации в JSON и восстановления.
/// Фиксирует граф, реестр NPC и словарь действий «как есть», без попыток починить
/// возможную рассинхронизацию между узлами и NPC (см. SnapshotMapper.Restore).
/// </summary>
/// <param name="Version">Версия формата снапшота. Начинается с 1.</param>
/// <param name="NodeIds">Все EntityId узлов графа, отсортированные по возрастанию.</param>
/// <param name="Edges">Все рёбра всех владельцев в стабильном порядке.</param>
/// <param name="Npcs">Все NPC в порядке возрастания EntityId.</param>
/// <param name="Actions">Все действия словаря в порядке возрастания ActionId.</param>
/// <param name="Rumors">Все принятые слухи по узлам-хранителям в стабильном порядке (с версии 2).</param>
/// <param name="Events">События сценария в стабильном порядке (с версии 2, опционально).</param>
/// <param name="Thresholds">Пороги активации/насыщения эмоций (с версии 3, опционально).</param>
/// <param name="MaxRumorsPerNpc">
/// Лимит хранилища слухов движка (с версии 11); null в версиях 1–10 → умолчание 256.
/// </param>
public sealed record SimulationSnapshot(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("nodeIds")] IReadOnlyList<int> NodeIds,
    [property: JsonPropertyName("edges")] IReadOnlyList<EdgeSnapshot> Edges,
    [property: JsonPropertyName("npcs")] IReadOnlyList<NpcSnapshot> Npcs,
    [property: JsonPropertyName("actions")] IReadOnlyList<ActionSnapshot> Actions,
    [property: JsonPropertyName("rumors")] IReadOnlyList<RumorSnapshot>? Rumors,
    [property: JsonPropertyName("events")] IReadOnlyList<EventSnapshot>? Events = null,
    [property: JsonPropertyName("thresholds")] EmotionThresholds? Thresholds = null,
    [property: JsonPropertyName("maxRumorsPerNpc")] int? MaxRumorsPerNpc = null,
    [property: JsonPropertyName("roleExpectations")] IReadOnlyList<RoleExpectationSnapshot>? RoleExpectations = null);

/// <summary>
/// Сериализуемое представление одного ребра (прямого или косвенного).
/// </summary>
/// <param name="OwnerId">EntityId узла-владельца, у которого хранится ребро.</param>
/// <param name="FromId">EntityId узла-источника ребра.</param>
/// <param name="ToId">EntityId узла-цели ребра.</param>
/// <param name="IsHistory">true, если ребро — <see cref="HistoryEdge"/>, иначе обычный <see cref="Edge"/>.</param>
/// <param name="Relationships">
/// Для <see cref="Edge"/> — одно текущее значение.
/// Для <see cref="HistoryEdge"/> — оставшееся окно истории от старого к текущему
/// (при переполнении кольцевого буфера самые старые записи вытеснены).
/// </param>
/// <param name="Initial">
/// Неизменное начальное значение ребра истории (с версии 9): переживает вытеснение окна
/// истории. null в версиях 1–8 и у ребер без истории; миграция версий 1–8 берёт самую
/// старую доступную запись истории.
/// </param>
/// <param name="MaxHistory">
/// Граница окна истории ребра (с версии 9); null в версиях 1–8 (мигрируется в 1024)
/// и у рёбер без истории.
/// </param>
public sealed record EdgeSnapshot(
    [property: JsonPropertyName("ownerId")] int OwnerId,
    [property: JsonPropertyName("fromId")] int FromId,
    [property: JsonPropertyName("toId")] int ToId,
    [property: JsonPropertyName("isHistory")] bool IsHistory,
    [property: JsonPropertyName("relationships")] IReadOnlyList<IRelationship> Relationships,
    [property: JsonPropertyName("initial")] IRelationship? Initial = null,
    [property: JsonPropertyName("maxHistory")] int? MaxHistory = null);

/// <summary>
/// Сериализуемое состояние одного NPC.
/// </summary>
/// <param name="EntityId">EntityId NPC.</param>
/// <param name="Extraversion">Экстраверсия личности ∈ [-1,1].</param>
/// <param name="Neuroticism">Нейротизм личности ∈ [-1,1].</param>
/// <param name="Emotions">Интенсивности эмоций в порядке <see cref="EmotionKind"/>:
/// 24 начиная с версии 6, 10 в версиях 1–5.</param>
/// <param name="LastUpdateTime">Момент последнего decay (критичен для ленивого затухания).</param>
/// <param name="Attitudes">Attitude к сущностям, отсортированные по targetEntityId.</param>
/// <param name="Praises">Praise действий, отсортированные по actionId.</param>
/// <param name="EmotionCauses">
/// Причина каждой эмоции по типам <see cref="EmotionKind"/> (с версии 8, ADR-016):
/// EntityId агента либо null (причина неизвестна). В версиях 1–7 поле отсутствует —
/// читается как «все причины неизвестны».
/// </param>
/// <param name="ExpressionFilter">
/// Фильтр выражения эмоций NPC (с версии 11): сериализованная форма встроенных
/// <c>Suppress</c>/<c>Mask</c> (см. <see cref="ExpressionFilterSnapshot"/>).
/// </param>
/// <param name="Merits">
/// Фоновая заслуженность сущностей (с версии 12, этап C): Merit(targetEntityId) ∈ [-1,1],
/// отсортированы по targetEntityId. В версиях 1–11 поле отсутствует — читается как «нет
/// оценок заслуженности».
/// </param>
/// <param name="Roles">
/// Социальные роли NPC (с версии 14, подэтап S2): нормализованные (Trim) строки,
/// отсортированы по <see cref="StringComparer.OrdinalIgnoreCase"/>. В версиях 1–13 поле
/// отсутствует — читается как «ролей нет».
/// </param>
public sealed record NpcSnapshot(
    [property: JsonPropertyName("entityId")] int EntityId,
    [property: JsonPropertyName("extraversion")] float Extraversion,
    [property: JsonPropertyName("neuroticism")] float Neuroticism,
    [property: JsonPropertyName("emotions")] IReadOnlyList<float> Emotions,
    [property: JsonPropertyName("lastUpdateTime")] float LastUpdateTime,
    [property: JsonPropertyName("attitudes")] IReadOnlyList<AttitudeSnapshot> Attitudes,
    [property: JsonPropertyName("praises")] IReadOnlyList<PraiseSnapshot> Praises,
    [property: JsonPropertyName("emotionCauses")] IReadOnlyList<int?>? EmotionCauses = null,
    [property: JsonPropertyName("expressionFilter")] ExpressionFilterSnapshot? ExpressionFilter = null,
    [property: JsonPropertyName("merits")] IReadOnlyList<MeritSnapshot>? Merits = null,
    [property: JsonPropertyName("roles")] IReadOnlyList<string>? Roles = null);

/// <summary>
/// Сериализованная форма фильтра выражения (снапшот v11). Поддерживаются два встроенных
/// семейства: <c>Kind = "suppress"</c> (список <see cref="Kinds"/>) и
/// <c>Kind = "mask"</c> (<see cref="Hidden"/>, <see cref="Shown"/>, <see cref="Intensity"/>).
/// </summary>
public sealed record ExpressionFilterSnapshot(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("kinds")] IReadOnlyList<int>? Kinds = null,
    [property: JsonPropertyName("hidden")] int? Hidden = null,
    [property: JsonPropertyName("shown")] int? Shown = null,
    [property: JsonPropertyName("intensity")] float? Intensity = null);

/// <summary>Attitude NPC к сущности.</summary>
public sealed record AttitudeSnapshot(
    [property: JsonPropertyName("targetEntityId")] int TargetEntityId,
    [property: JsonPropertyName("value")] float Value);

/// <summary>Фоновая заслуженность сущности для NPC (этап C, с версии 12): Merit ∈ [-1,1].</summary>
public sealed record MeritSnapshot(
    [property: JsonPropertyName("targetEntityId")] int TargetEntityId,
    [property: JsonPropertyName("value")] float Value);

/// <summary>Praise NPC к действию.</summary>
public sealed record PraiseSnapshot(
    [property: JsonPropertyName("actionId")] int ActionId,
    [property: JsonPropertyName("value")] float Value);

/// <summary>
/// Ролевое ожидание (подэтап S2, с версии 14): ожидаемость действия ∈ [-1,1] для носителя
/// роли — разделяемая социальная норма [П]. Роль нормализована Trim'ом; записи отсортированы
/// по (OrdinalIgnoreCase роли, actionId). Ссылочная целостность с <c>snapshot.Actions</c>
/// НЕ проверяется: ActionDictionary — необязательный разреженный словарь объективных
/// эффектов, чисто атрибутивное действие без записи в нём валидно (по образцу
/// PraiseSnapshot, спецификация S2 §4.2).
/// </summary>
public sealed record RoleExpectationSnapshot(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("actionId")] int ActionId,
    [property: JsonPropertyName("expectedness")] float Expectedness);

/// <summary>Объективный эффект действия в словаре игры.</summary>
public sealed record ActionSnapshot(
    [property: JsonPropertyName("actionId")] int ActionId,
    [property: JsonPropertyName("effect")] float Effect);

/// <summary>
/// Сериализуемое представление принятого слуха, хранящегося у узла-хранителя.
/// </summary>
/// <param name="OwnerId">EntityId узла, у которого хранится слух.</param>
/// <param name="FromId">Источник отношения в слухе.</param>
/// <param name="ToId">Цель отношения в слухе.</param>
/// <param name="Relationship">Полиморфное отношение (сериализуется через реестр).</param>
/// <param name="Certainty">Уверенность в слухе ∈ [0,1].</param>
/// <param name="SourceId">Кто сообщил слух.</param>
/// <param name="Time">Момент получения слуха.</param>
public sealed record RumorSnapshot(
    [property: JsonPropertyName("ownerId")] int OwnerId,
    [property: JsonPropertyName("fromId")] int FromId,
    [property: JsonPropertyName("toId")] int ToId,
    [property: JsonPropertyName("relationship")] IRelationship Relationship,
    [property: JsonPropertyName("certainty")] float Certainty,
    [property: JsonPropertyName("sourceId")] int SourceId,
    [property: JsonPropertyName("time")] float Time);

/// <summary>
/// Сериализуемое представление одного шага сценария.
/// </summary>
/// <param name="PerceiverId">
/// Для события — кто воспринимает; для наблюдения — наблюдатель;
/// для передачи информации — говорящий.
/// </param>
/// <param name="AgentId">Агент события (кто совершил действие).</param>
/// <param name="ActionId">Идентификатор действия.</param>
/// <param name="PatientId">
/// Для события — пациент; для наблюдения — тот, кого наблюдают;
/// для передачи информации — слушающий.
/// </param>
/// <param name="Dc">Достоверность события ∈ [0,1] (вычисляемая, сохраняется для обратной совместимости).</param>
/// <param name="Time">Момент времени шага.</param>
/// <param name="Status">Статус события (с версии 4).</param>
/// <param name="Certainty">Уверенность в событии при статусе Prospective; для передачи информации — конфиденциальность.</param>
/// <param name="Kind">Тип шага (с версии 5).</param>
/// <param name="Deservingness">
/// Контекстное переопределение заслуженности исхода (с версии 12, этап C; только для
/// <see cref="StepKind.Event"/>): null — фоновый расчёт из Merit, явный <c>0</c> —
/// действующий ноль.
/// </param>
/// <param name="PresumedDesirabilityForOther">
/// Контекстное переопределение предполагаемой желательности для другого (с версии 12,
/// этап C; только для <see cref="StepKind.Event"/>): null — effect действия, явный
/// <c>0</c> — осознанная нейтральность для другого.
/// </param>
/// <param name="ActiveAgentRole">
/// Контекстная роль агента (с версии 14, подэтап S2; только для <see cref="StepKind.Event"/>):
/// ожидаемость действия оценивается только по ней (Origin = Explicit). null — автоматический
/// перебор ролей зарегистрированного агента (A2). Нормализована Trim'ом.
/// </param>
public sealed record EventSnapshot(
    [property: JsonPropertyName("perceiverId")] int PerceiverId,
    [property: JsonPropertyName("agentId")] int AgentId,
    [property: JsonPropertyName("actionId")] int ActionId,
    [property: JsonPropertyName("patientId")] int PatientId,
    [property: JsonPropertyName("dc")] float Dc,
    [property: JsonPropertyName("time")] float Time,
    [property: JsonPropertyName("status")] EventStatus Status = EventStatus.Occurred,
    [property: JsonPropertyName("certainty")] float Certainty = 1f,
    [property: JsonPropertyName("kind")] StepKind Kind = StepKind.Event,
    [property: JsonPropertyName("deservingness")] float? Deservingness = null,
    [property: JsonPropertyName("presumedDesirabilityForOther")] float? PresumedDesirabilityForOther = null,
    [property: JsonPropertyName("activeAgentRole")] string? ActiveAgentRole = null);
