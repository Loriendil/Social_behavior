using RelationshipCore.Dynamics;
using RelationshipCore.Persistence;

namespace RelationshipSimulator;

/// <summary>
/// Строка DataGrid для одного шага сценария — прямое соответствие вызову
/// <see cref="RelationshipCore.Simulation.SocialDynamicsEngine.Perceive(int, GameEvent, float)"/>.
/// Обычный POCO: значения читаются только в момент запуска сценария, живой реактивности не нужно.
/// </summary>
public sealed class EventRow
{
    /// <summary>Тип шага сценария (E6-W10).</summary>
    public StepKind Kind { get; set; } = StepKind.Event;

    public int PerceiverId { get; set; }

    public int AgentId { get; set; }

    public int ActionId { get; set; }

    public int PatientId { get; set; }

    /// <summary>Статус события: свершилось / ожидается / не произошло.</summary>
    public EventStatus Status { get; set; } = EventStatus.Occurred;

    /// <summary>
    /// Уверенность в событии при статусе <see cref="EventStatus.Prospective"/>; для остальных
    /// статусов не используется, но сохраняется для удобства редактирования.
    /// </summary>
    public float Certainty { get; set; } = 1f;

    /// <summary>
    /// Вычисляемая достоверность для совместимости с движком: Occurred → 1,
    /// Prospective → Certainty, Disconfirmed → 0. Единая формула — <see cref="GameEvent.ComputeDc"/>.
    /// </summary>
    public float Dc => GameEvent.ComputeDc(Status, Certainty);

    /// <summary>
    /// Контекстное переопределение заслуженности исхода (этап C; только для шага Event):
    /// null — фоновый расчёт из Merit(patient), явный 0 — действующий ноль.
    /// </summary>
    public float? Deservingness { get; set; }

    /// <summary>
    /// Контекстное переопределение предполагаемой желательности события для пациента
    /// (этап C; только для шага Event): null — effect действия, явный 0 — осознанная
    /// нейтральность для другого (Fortunes и сопутствующий Well-being обнуляются).
    /// </summary>
    public float? PresumedDesirabilityForOther { get; set; }

    /// <summary>
    /// Контекстная роль агента (подэтап S2; только для шага Event): ожидаемость действия
    /// оценивается только по ней (Origin = Explicit) — работает при нескольких ролях
    /// агента, ошибочной атрибуции и UnknownAgent («неизвестный в форме»). null —
    /// автоматический перебор ролей зарегистрированного агента (A2). Пустая/пробельная
    /// строка отклоняется валидацией сценария; отсутствие роли кодируется null.
    /// </summary>
    public string? ActiveAgentRole { get; set; }

    public float Time { get; set; }
}
